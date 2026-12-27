using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Hardware.Display;
using Android.Media;
using Android.Media.Projection;
using Android.OS;
using Android.Views;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;

using OperationCanceledException = System.OperationCanceledException;

namespace QuantumHub.Mobile.App;

/// <summary>Запрос screen.start.</summary>
/// <param name="MaxSize">Длинная сторона кадра, пикселей.</param>
/// <param name="Fps">Не чаще, кадров в секунду.</param>
/// <param name="Quality">Качество JPEG, 1–100.</param>
/// <param name="Audio">Передавать и звук приложений (Android 10+). Банки и часть игр его не отдают — это решает Android.</param>
internal sealed record ScreenOptions(int MaxSize = 1280, int Fps = 30, int Quality = 70, bool Audio = true);

/// <summary>
/// screen: показ экрана на ПК. screen.start спрашивает у пользователя разрешение (так требует Android, каждый раз) и
/// отвечает номером потока, в котором пойдут кадры JPEG. screen.stop останавливает. Если показ остановил сам
/// пользователь, приходит событие screen.stopped.
/// </summary>
internal sealed class ScreenFeature(LinkService service) : IPhoneFeature
{
    public const string FeatureName = "screen";
    private static readonly TimeSpan ConsentTimeout = TimeSpan.FromSeconds(90);

    private readonly Lock _gate = new();
    private ScreenCapture? _capture;
    private uint _nextStream;

    public string Name => FeatureName;

    public void Attach(LinkConnection link)
    {
        link.Handle("screen.start", (request, token) => StartAsync(link, request.Payload.AsJson<ScreenOptions>() ?? new ScreenOptions(), token));
        link.Handle("screen.stop", (_, _) =>
        {
            StopCapture();
            return ValueTask.FromResult(LinkPayload.Empty);
        });
    }

    public void Detach() => StopCapture();

    private async ValueTask<LinkPayload> StartAsync(LinkConnection link, ScreenOptions options, CancellationToken token)
    {
        StopCapture();
        options = options with
        {
            MaxSize = Math.Clamp(options.MaxSize, 320, 4096),
            Fps = Math.Clamp(options.Fps, 1, 60),
            Quality = Math.Clamp(options.Quality, 10, 100),
        };

        var consent = await ProjectionConsent.RequestAsync(service, ConsentTimeout, token)
                      ?? throw new LinkException(LinkStatus.LinkDenied, Text.T("Показ экрана не разрешён на телефоне.", "Screen sharing was not allowed on the phone."));

        // Порядок важен для Android 14+: сначала тип mediaProjection у службы, потом сама проекция.
        service.SetProjecting(true);
        try
        {
            var manager = SystemServices.Get<MediaProjectionManager>(service, Context.MediaProjectionService);
            var projection = manager.GetMediaProjection(consent.ResultCode, consent.Data)
                             ?? throw new LinkException(LinkStatus.LinkError, "No media projection.");
            uint stream;
            ScreenCapture capture;
            lock (_gate)
            {
                stream = ++_nextStream;
                capture = new ScreenCapture(service, projection, options, link, stream, PlaybackAudio.StreamFor(stream), () =>
                {
                    lock (_gate)
                    {
                        if (_capture?.Stream == stream) _capture = null;
                    }
                });
                _capture = capture;
            }
            capture.Start();
            return LinkPayload.Json(new
            {
                stream,
                width = capture.Width,
                height = capture.Height,
                contentType = "image/jpeg",
                audioStream = capture.AudioStream,
                audioFormat = capture.AudioStream == 0 ? null : PlaybackAudio.Format,
            });
        }
        catch
        {
            service.SetProjecting(false);
            throw;
        }
    }

    private void StopCapture()
    {
        ScreenCapture? capture;
        lock (_gate)
        {
            capture = _capture;
            _capture = null;
        }
        capture?.Stop(byUser: false);
    }
}

/// <summary>Согласие на запись экрана. Его может дать только человек, в системном окне.</summary>
internal static class ProjectionConsent
{
    private const int NotificationId = 2;
    private static TaskCompletionSource<Consent?>? _pending;

    internal sealed record Consent(int ResultCode, Intent Data);

    /// <summary>
    /// Открывает системный запрос. Из фона Android не даёт открывать окна, поэтому, если приложение не на экране,
    /// показывается уведомление: нажатие на него и откроет запрос.
    /// </summary>
    public static async Task<Consent?> RequestAsync(Context context, TimeSpan timeout, CancellationToken token)
    {
        var pending = new TaskCompletionSource<Consent?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _pending, pending)?.TrySetResult(null);

        var intent = new Intent(context, typeof(ProjectionActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.NoAnimation);
        var manager = SystemServices.Get<NotificationManager>(context, Context.NotificationService);
        if (MainActivity.IsVisible)
        {
            context.StartActivity(intent);
        }
        else
        {
            var notification = new Notification.Builder(context, LinkService.AlertChannelId)
                .SetContentTitle(Text.T("ПК просит показать экран", "The PC asks to see the screen"))!
                .SetContentText(Text.T("Нажми, чтобы разрешить", "Tap to allow"))!
                .SetSmallIcon(Resource.Drawable.ic_notification)!
                .SetAutoCancel(true)!
                .SetCategory(Notification.CategoryCall)!
                .SetContentIntent(PendingIntent.GetActivity(context, 1, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent))!
                .Build()!;
            manager.Notify(NotificationId, notification);
        }

        try
        {
            return await pending.Task.WaitAsync(timeout, token);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            return null;
        }
        finally
        {
            manager.Cancel(NotificationId);
            Interlocked.CompareExchange(ref _pending, null, pending);
        }
    }

    public static void Complete(Consent? consent) => _pending?.TrySetResult(consent);
}

/// <summary>Прозрачное окно, которое только открывает системный запрос и передаёт ответ службе.</summary>
[Activity(Exported = false, Theme = "@android:style/Theme.Translucent.NoTitleBar", ExcludeFromRecents = true,
    LaunchMode = Android.Content.PM.LaunchMode.SingleTop)]
public sealed class ProjectionActivity : Activity
{
    private const int RequestCode = 1;
    private bool _answered;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (savedInstanceState is not null) return;

        // Звук экрана Android отдаёт только с разрешением на запись звука. Откажут — экран пойдёт без звука.
        if (OperatingSystem.IsAndroidVersionAtLeast(29) &&
            CheckSelfPermission(Android.Manifest.Permission.RecordAudio) != Android.Content.PM.Permission.Granted)
            RequestPermissions([Android.Manifest.Permission.RecordAudio], RequestCode);
        else
            AskForScreen();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Android.Content.PM.Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        AskForScreen();
    }

    private void AskForScreen()
    {
        var manager = SystemServices.Get<MediaProjectionManager>(this, MediaProjectionService);
        StartActivityForResult(manager.CreateScreenCaptureIntent(), RequestCode);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != RequestCode) return;
        _answered = true;
        ProjectionConsent.Complete(resultCode == Result.Ok && data is not null ? new ProjectionConsent.Consent((int)resultCode, data) : null);
        Finish();
    }

    protected override void OnDestroy()
    {
        if (!_answered && IsFinishing) ProjectionConsent.Complete(null);
        base.OnDestroy();
    }
}

/// <summary>
/// Запись экрана: виртуальный дисплей пишет в ImageReader, каждый кадр сжимается в JPEG и уходит в поток. Если сеть
/// не успевает, кадр выбрасывается: лучше показать свежий кадр позже, чем старый вовремя.
/// </summary>
internal sealed class ScreenCapture : Java.Lang.Object, ImageReader.IOnImageAvailableListener, DisplayManager.IDisplayListener
{
    private readonly LinkService _service;
    private readonly MediaProjection _projection;
    private readonly ScreenOptions _options;
    private readonly LinkConnection _link;
    private readonly Action _onStopped;
    private readonly MemoryStream _jpeg = new();
    private HandlerThread? _thread;
    private Handler? _handler;
    private ImageReader? _reader;
    private VirtualDisplay? _display;
    private Bitmap? _bitmap;
    private int _dpi;
    private long _lastFrame;
    private int _stopped;

    private PlaybackAudio? _audio;
    private readonly uint _audioStream;

    public ScreenCapture(LinkService service, MediaProjection projection, ScreenOptions options, LinkConnection link, uint stream,
        uint audioStream, Action onStopped)
    {
        _audioStream = audioStream;
        _service = service;
        _projection = projection;
        _options = options;
        _link = link;
        _onStopped = onStopped;
        Stream = stream;
    }

    public uint Stream { get; }

    /// <summary>Номер потока звука или 0, если звука нет: выключен, нет разрешения или Android старше 10.</summary>
    public uint AudioStream => _audio is null ? 0 : _audioStream;
    public int Width { get; private set; }
    public int Height { get; private set; }

    public void Start()
    {
        _thread = new HandlerThread("qh-screen");
        _thread.Start();
        _handler = new Handler(_thread.Looper!);

        // Android 14+ не даст создать дисплей без зарегистрированного callback.
        _projection.RegisterCallback(new StopCallback(this), _handler);
        (Width, Height, _dpi) = Measure();
        _reader = NewReader();
        _display = _projection.CreateVirtualDisplay("QuantumHub", Width, Height, _dpi, (DisplayFlags)(int)VirtualDisplayFlags.AutoMirror, _reader.Surface, null, _handler)
                   ?? throw new LinkException(LinkStatus.LinkError, "No virtual display.");
        SystemServices.Get<DisplayManager>(_service, Context.DisplayService).RegisterDisplayListener(this, _handler);
        if (_options.Audio) _audio = PlaybackAudio.TryStart(_service, _projection, _link, _audioStream);
    }

    public void Stop(bool byUser)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
        try
        {
            SystemServices.Get<DisplayManager>(_service, Context.DisplayService).UnregisterDisplayListener(this);
            _display?.Release();
            _reader?.Close();
            if (!byUser) _projection.Stop();
        }
        catch (Java.Lang.Exception)
        {
        }
        _audio?.Stop();
        _thread?.QuitSafely();
        _bitmap?.Recycle();
        _link.TrySendStream(Stream, LinkPayload.Empty, end: true);
        if (byUser)
        {
            try { _link.Publish("screen.stopped", LinkPayload.Json(new { stream = Stream })); }
            catch (LinkException) { }
        }
        _service.SetProjecting(false);
        _onStopped();
    }

    private ImageReader NewReader()
    {
        var reader = ImageReader.NewInstance(Width, Height, (ImageFormatType)1 /* PixelFormat.RGBA_8888 */, 3);
        reader.SetOnImageAvailableListener(this, _handler);
        return reader;
    }

    /// <summary>Размер экрана, уменьшенный до <see cref="ScreenOptions.MaxSize"/>. Стороны чётные: так любят кодеки.</summary>
    private (int Width, int Height, int Dpi) Measure()
    {
        var windows = SystemServices.Get<IWindowManager>(_service, Context.WindowService);
        int width, height;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
        {
            var bounds = windows.CurrentWindowMetrics.Bounds;
            width = bounds.Width();
            height = bounds.Height();
        }
        else
        {
            var metrics = new Android.Util.DisplayMetrics();
#pragma warning disable CA1422
            windows.DefaultDisplay!.GetRealMetrics(metrics);
#pragma warning restore CA1422
            width = metrics.WidthPixels;
            height = metrics.HeightPixels;
        }

        var scale = Math.Min(1.0, (double)_options.MaxSize / Math.Max(width, height));
        var dpi = (int)_service.Resources!.DisplayMetrics!.DensityDpi;
        return (Math.Max(2, (int)(width * scale) & ~1), Math.Max(2, (int)(height * scale) & ~1), dpi);
    }

    public void OnImageAvailable(ImageReader? reader)
    {
        // Исключение на потоке Java убивает весь процесс, поэтому здесь ловится всё.
        Android.Media.Image? image = null;
        Bitmap? frame = null;
        try
        {
            image = reader?.AcquireLatestImage();
            if (image is null || _stopped != 0) return;

            var now = SystemClock.ElapsedRealtime();
            if (now - _lastFrame < 1000 / _options.Fps) return;
            _lastFrame = now;

            var plane = image.GetPlanes()![0];
            var rowPixels = plane.RowStride / plane.PixelStride;
            var height = image.Height;
            var width = image.Width;
            if (_bitmap is null || _bitmap.Width != rowPixels || _bitmap.Height != height)
            {
                _bitmap?.Recycle();
                _bitmap = Bitmap.CreateBitmap(rowPixels, height, Bitmap.Config.Argb8888!);
            }
            _bitmap!.CopyPixelsFromBuffer(plane.Buffer!);
            // Буфер больше не нужен: отдаём его ImageReader как можно раньше.
            image.Close();
            image = null;

            // Строки бывают длиннее картинки: лишнее справа отрезаем.
            if (rowPixels != width) frame = Bitmap.CreateBitmap(_bitmap, 0, 0, width, height);
            _jpeg.SetLength(0);
            (frame ?? _bitmap).Compress(Bitmap.CompressFormat.Jpeg!, _options.Quality, _jpeg);
            _link.TrySendStream(Stream, new LinkPayload("image/jpeg", _jpeg.ToArray()));
        }
        catch (LinkException)
        {
            Stop(byUser: false);
        }
        catch (Exception ex)
        {
            // Кадр пришёл в момент поворота экрана или остановки: следующий будет нормальным.
            Android.Util.Log.Warn("QuantumHub", $"Screen frame skipped: {ex.Message}");
        }
        finally
        {
            // Dispose у обёртки не закрывает объект Java: Image и Bitmap надо закрыть явно.
            image?.Close();
            frame?.Recycle();
        }
    }

    public void OnDisplayChanged(int displayId)
    {
        if (displayId != Display.DefaultDisplay || _stopped != 0 || _display is null) return;
        var (width, height, dpi) = Measure();
        if (width == Width && height == Height) return;

        // Повернули экран: дисплей тот же, меняется только размер. Новую проекцию Android 14+ создать не даст.
        (Width, Height, _dpi) = (width, height, dpi);
        var old = _reader;
        _reader = NewReader();
        _display.Resize(Width, Height, _dpi);
        _display.Surface = _reader.Surface;
        old?.Close();
        try { _link.Publish("screen.resized", LinkPayload.Json(new { stream = Stream, width = Width, height = Height })); }
        catch (LinkException) { }
    }

    public void OnDisplayAdded(int displayId) { }

    public void OnDisplayRemoved(int displayId) { }

    private sealed class StopCallback(ScreenCapture capture) : MediaProjection.Callback
    {
        public override void OnStop() => capture.Stop(byUser: true);
    }
}
