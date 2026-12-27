using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Media;
using Android.OS;
using Android.Runtime;
using Android.Util;
using Android.Views;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;
using OperationCanceledException = System.OperationCanceledException;

namespace QuantumHub.Mobile.App;

/// <summary>Запрос camera.start.</summary>
/// <param name="Camera">"back", "front" или id камеры из camera.list.</param>
/// <param name="Width">Желаемая ширина кадра. Берётся ближайший размер, который умеет камера.</param>
/// <param name="Height">Желаемая высота.</param>
/// <param name="Fps">Не чаще, кадров в секунду.</param>
/// <param name="Quality">Качество JPEG, 1–100.</param>
internal sealed record CameraOptions(string Camera = "back", int Width = 1280, int Height = 720, int Fps = 30, int Quality = 75);

/// <summary>
/// camera: камера телефона на ПК. camera.list — какие есть камеры, camera.start — поток JPEG, camera.stop — стоп.
/// Кадры идут как их отдаёт сенсор, обычно горизонтально; в ответе есть rotation, на сколько их повернуть, и mirror
/// для фронтальной камеры.
/// </summary>
internal sealed class CameraFeature(LinkService service) : IPhoneFeature
{
    public const string FeatureName = "camera";

    private readonly Lock _gate = new();
    private CameraCapture? _capture;
    private uint _nextStream = 1000;

    public string Name => FeatureName;

    public void Attach(LinkConnection link)
    {
        link.Handle("camera.list", (_, _) => ValueTask.FromResult(LinkPayload.Json(List())));
        link.Handle("camera.start", (request, token) => StartAsync(link, request.Payload.AsJson<CameraOptions>() ?? new CameraOptions(), token));
        link.Handle("camera.stop", (_, _) =>
        {
            StopCapture();
            return ValueTask.FromResult(LinkPayload.Empty);
        });
    }

    public void Detach() => StopCapture();

    private CameraManager Manager => SystemServices.Get<CameraManager>(service, Context.CameraService);

    private List<object> List()
    {
        var list = new List<object>();
        foreach (var id in Manager.GetCameraIdList())
        {
            var traits = Manager.GetCameraCharacteristics(id);
            list.Add(new
            {
                id,
                facing = Facing(traits),
                sensorOrientation = SensorOrientation(traits),
                sizes = Sizes(traits).Select(s => new[] { s.Width, s.Height }).ToList(),
            });
        }
        return list;
    }

    private async ValueTask<LinkPayload> StartAsync(LinkConnection link, CameraOptions options, CancellationToken token)
    {
        StopCapture();
        options = options with
        {
            Width = Math.Clamp(options.Width, 160, 3840),
            Height = Math.Clamp(options.Height, 120, 2160),
            Fps = Math.Clamp(options.Fps, 1, 60),
            Quality = Math.Clamp(options.Quality, 10, 100),
        };

        var id = Pick(options.Camera) ?? throw new LinkException(LinkStatus.LinkNotFound, $"No camera {options.Camera}.");
        if (!await CameraConsent.RequestAsync(service, TimeSpan.FromSeconds(90), token))
            throw new LinkException(LinkStatus.LinkDenied, Text.T("Камера не разрешена на телефоне.", "The camera was not allowed on the phone."));

        var traits = Manager.GetCameraCharacteristics(id);
        var size = Closest(Sizes(traits), options.Width, options.Height);
        uint stream;
        CameraCapture capture;
        lock (_gate)
        {
            stream = ++_nextStream;
            capture = new CameraCapture(service, link, stream, options, size, () =>
            {
                lock (_gate)
                {
                    if (_capture?.Stream == stream) _capture = null;
                }
            });
            _capture = capture;
        }

        try
        {
            await capture.StartAsync(Manager, id, token);
        }
        catch
        {
            capture.Stop();
            throw;
        }

        var facing = Facing(traits);
        return LinkPayload.Json(new
        {
            stream,
            camera = id,
            facing,
            width = size.Width,
            height = size.Height,
            rotation = SensorOrientation(traits),
            mirror = facing == "front",
            contentType = "image/jpeg",
        });
    }

    private void StopCapture()
    {
        CameraCapture? capture;
        lock (_gate)
        {
            capture = _capture;
            _capture = null;
        }
        capture?.Stop();
    }

    private string? Pick(string wanted)
    {
        var ids = Manager.GetCameraIdList();
        if (ids.Contains(wanted)) return wanted;
        return ids.FirstOrDefault(id => Facing(Manager.GetCameraCharacteristics(id)) == wanted) ?? ids.FirstOrDefault();
    }

    private static string Facing(CameraCharacteristics traits) =>
        ((Java.Lang.Integer?)traits.Get(CameraCharacteristics.LensFacing!))?.IntValue() switch
        {
            (int)LensFacing.Front => "front",
            (int)LensFacing.Back => "back",
            _ => "external",
        };

    private static int SensorOrientation(CameraCharacteristics traits) =>
        ((Java.Lang.Integer?)traits.Get(CameraCharacteristics.SensorOrientation!))?.IntValue() ?? 0;

    private static Size[] Sizes(CameraCharacteristics traits)
    {
        var map = traits.Get(CameraCharacteristics.ScalerStreamConfigurationMap!)?.JavaCast<Android.Hardware.Camera2.Params.StreamConfigurationMap>();
        return map?.GetOutputSizes((int)ImageFormatType.Yuv420888) ?? [];
    }

    /// <summary>Тот же формат кадра и площадь не больше заказанной; если такого нет — просто ближайший по площади.</summary>
    private static Size Closest(Size[] sizes, int width, int height)
    {
        if (sizes.Length == 0) return new Size(width, height);
        var aspect = (double)width / height;
        var area = width * height;
        return sizes
            .OrderBy(s => Math.Abs((double)s.Width / s.Height - aspect) > 0.02 ? 1 : 0)
            .ThenBy(s => s.Width * s.Height > area ? 1 : 0)
            .ThenBy(s => Math.Abs(s.Width * s.Height - area))
            .First();
    }
}

/// <summary>
/// Разрешение на камеру и тип camera у службы. И то и другое Android даёт, только пока приложение на экране, поэтому из
/// фона сначала показывается уведомление.
/// </summary>
internal static class CameraConsent
{
    private const int NotificationId = 3;
    private static TaskCompletionSource<bool>? _pending;

    public static async Task<bool> RequestAsync(LinkService service, TimeSpan timeout, CancellationToken token)
    {
        var granted = service.CheckSelfPermission(Android.Manifest.Permission.Camera) == Permission.Granted;
        if (granted && MainActivity.IsVisible)
        {
            service.SetCamera(true);
            return true;
        }

        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _pending, pending)?.TrySetResult(false);

        var intent = new Intent(service, typeof(CameraActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.NoAnimation);
        var manager = SystemServices.Get<NotificationManager>(service, Context.NotificationService);
        if (MainActivity.IsVisible)
        {
            service.StartActivity(intent);
        }
        else
        {
            manager.Notify(NotificationId, new Notification.Builder(service, LinkService.AlertChannelId)
                .SetContentTitle(Text.T("ПК просит камеру", "The PC asks for the camera"))!
                .SetContentText(Text.T("Нажми, чтобы включить", "Tap to turn it on"))!
                .SetSmallIcon(Resource.Drawable.ic_notification)!
                .SetAutoCancel(true)!
                .SetCategory(Notification.CategoryCall)!
                .SetContentIntent(PendingIntent.GetActivity(service, 2, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent))!
                .Build()!);
        }

        try
        {
            return await pending.Task.WaitAsync(timeout, token);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            return false;
        }
        finally
        {
            manager.Cancel(NotificationId);
            Interlocked.CompareExchange(ref _pending, null, pending);
        }
    }

    public static void Complete(bool allowed) => _pending?.TrySetResult(allowed);
}

/// <summary>Прозрачное окно: спрашивает разрешение на камеру и, пока приложение на экране, включает тип camera у службы.</summary>
[Activity(Exported = false, Theme = "@android:style/Theme.Translucent.NoTitleBar", ExcludeFromRecents = true,
    LaunchMode = Android.Content.PM.LaunchMode.SingleTop)]
public sealed class CameraActivity : Activity
{
    private bool _answered;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (CheckSelfPermission(Android.Manifest.Permission.Camera) == Permission.Granted) Answer(true);
        else RequestPermissions([Android.Manifest.Permission.Camera], 1);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        Answer(grantResults.Length > 0 && grantResults[0] == Permission.Granted);
    }

    private void Answer(bool allowed)
    {
        _answered = true;
        if (allowed)
        {
            try
            {
                LinkService.Current?.SetCamera(true);
            }
            catch (Java.Lang.Exception)
            {
                allowed = false;
            }
        }
        CameraConsent.Complete(allowed && LinkService.Current is not null);
        Finish();
    }

    protected override void OnDestroy()
    {
        if (!_answered) CameraConsent.Complete(false);
        base.OnDestroy();
    }
}

/// <summary>Съёмка: Camera2 пишет YUV в ImageReader, каждый кадр сжимается в JPEG и уходит в поток.</summary>
internal sealed class CameraCapture : Java.Lang.Object, ImageReader.IOnImageAvailableListener
{
    private readonly LinkService _service;
    private readonly LinkConnection _link;
    private readonly CameraOptions _options;
    private readonly Size _size;
    private readonly Action _onStopped;
    private readonly MemoryStream _jpeg = new();
    private HandlerThread? _thread;
    private Handler? _handler;
    private ImageReader? _reader;
    private CameraDevice? _device;
    private CameraCaptureSession? _session;
    private byte[] _nv21 = [];
    private byte[] _plane = [];
    private long _lastFrame;
    private int _stopped;

    public CameraCapture(LinkService service, LinkConnection link, uint stream, CameraOptions options, Size size, Action onStopped)
    {
        _service = service;
        _link = link;
        Stream = stream;
        _options = options;
        _size = size;
        _onStopped = onStopped;
    }

    public uint Stream { get; }

    public async Task StartAsync(CameraManager manager, string id, CancellationToken token)
    {
        _thread = new HandlerThread("qh-camera");
        _thread.Start();
        _handler = new Handler(_thread.Looper!);
        _reader = ImageReader.NewInstance(_size.Width, _size.Height, ImageFormatType.Yuv420888, 3);
        _reader.SetOnImageAvailableListener(this, _handler);

        var opened = new TaskCompletionSource<CameraDevice>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.OpenCamera(id, new DeviceCallback(this, opened), _handler);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        _device = await opened.Task.WaitAsync(timeout.Token);

        var configured = new TaskCompletionSource<CameraCaptureSession>(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable CA1422 // SessionConfiguration появилась только в API 28, а минимум у нас 26.
        _device.CreateCaptureSession([_reader.Surface!], new SessionCallback(configured), _handler);
#pragma warning restore CA1422
        _session = await configured.Task.WaitAsync(timeout.Token);

        var request = _device.CreateCaptureRequest(CameraTemplate.Record);
        request.AddTarget(_reader.Surface!);
        if (FpsRange(manager.GetCameraCharacteristics(id)) is { } range)
            request.Set(CaptureRequest.ControlAeTargetFpsRange!, range);
        _session.SetRepeatingRequest(request.Build(), null, _handler);
    }

    /// <summary>Диапазон, у которого верх ровно заказанные кадры: тогда камера не тормозит выдержку ради темноты сильнее нужного.</summary>
    private Android.Util.Range? FpsRange(CameraCharacteristics traits)
    {
        var ranges = traits.Get(CameraCharacteristics.ControlAeAvailableTargetFpsRanges!)?.JavaCast<Java.Lang.Object>();
        if (ranges is null) return null;
        var array = JNIEnv.GetArray<Android.Util.Range>(ranges.Handle);
        return array?
            .Select(r => (Range: r, Low: ((Java.Lang.Integer)r.Lower!).IntValue(), High: ((Java.Lang.Integer)r.Upper!).IntValue()))
            .Where(r => r.High <= _options.Fps)
            .OrderByDescending(r => r.High).ThenBy(r => r.Low)
            .Select(r => r.Range)
            .FirstOrDefault();
    }

    public void Stop()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
        try
        {
            _session?.Close();
            _device?.Close();
            _reader?.Close();
        }
        catch (Java.Lang.Exception)
        {
        }
        _thread?.QuitSafely();
        try { _link.TrySendStream(Stream, LinkPayload.Empty, end: true); }
        catch (LinkException) { }
        try { _service.SetCamera(false); }
        catch (Java.Lang.Exception) { }
        _onStopped();
    }

    public void OnImageAvailable(ImageReader? reader)
    {
        Android.Media.Image? image = null;
        try
        {
            image = reader?.AcquireLatestImage();
            if (image is null || _stopped != 0) return;

            var now = SystemClock.ElapsedRealtime();
            if (now - _lastFrame < 1000 / _options.Fps) return;
            _lastFrame = now;

            var width = image.Width;
            var height = image.Height;
            ToNv21(image, width, height);
            image.Close();
            image = null;

            using var yuv = new YuvImage(_nv21, ImageFormatType.Nv21, width, height, null);
            _jpeg.SetLength(0);
            yuv.CompressToJpeg(new Rect(0, 0, width, height), _options.Quality, _jpeg);
            _link.TrySendStream(Stream, new LinkPayload("image/jpeg", _jpeg.ToArray()));
        }
        catch (LinkException)
        {
            Stop();
        }
        catch (Exception ex)
        {
            Log.Warn("QuantumHub", $"Camera frame skipped: {ex.Message}");
        }
        finally
        {
            image?.Close();
        }
    }

    /// <summary>
    /// YUV_420_888 в NV21: строка яркости, потом пары V,U. Шаги строк и пикселей у каждого телефона свои, поэтому
    /// копируем по ним, а не одним куском.
    /// </summary>
    private void ToNv21(Android.Media.Image image, int width, int height)
    {
        var size = width * height;
        if (_nv21.Length != size * 3 / 2) _nv21 = new byte[size * 3 / 2];
        var planes = image.GetPlanes()!;

        var y = Read(planes[0]);
        var rowStride = planes[0].RowStride;
        for (var row = 0; row < height; row++)
            Buffer.BlockCopy(y, row * rowStride, _nv21, row * width, Math.Min(width, y.Length - row * rowStride));

        var u = Read(planes[1]).ToArray();
        var v = Read(planes[2]);
        var uvRow = planes[1].RowStride;
        var uvPixel = planes[1].PixelStride;
        var offset = size;
        for (var row = 0; row < height / 2; row++)
        {
            for (var col = 0; col < width / 2; col++)
            {
                var index = row * uvRow + col * uvPixel;
                _nv21[offset++] = index < v.Length ? v[index] : (byte)128;
                _nv21[offset++] = index < u.Length ? u[index] : (byte)128;
            }
        }
    }

    private byte[] Read(Android.Media.Image.Plane plane)
    {
        var buffer = plane.Buffer!;
        buffer.Rewind();
        var length = buffer.Remaining();
        if (_plane.Length != length) _plane = new byte[length];
        buffer.Get(_plane, 0, length);
        return _plane;
    }

    private sealed class DeviceCallback(CameraCapture capture, TaskCompletionSource<CameraDevice> opened) : CameraDevice.StateCallback
    {
        public override void OnOpened(CameraDevice camera) => opened.TrySetResult(camera);

        public override void OnDisconnected(CameraDevice camera)
        {
            opened.TrySetException(new LinkException(LinkStatus.LinkBusy, "The camera is used by another app."));
            capture.Stop();
        }

        public override void OnError(CameraDevice camera, CameraError error)
        {
            opened.TrySetException(new LinkException(LinkStatus.LinkError, $"Camera error {error}."));
            capture.Stop();
        }
    }

    private sealed class SessionCallback(TaskCompletionSource<CameraCaptureSession> configured) : CameraCaptureSession.StateCallback
    {
        public override void OnConfigured(CameraCaptureSession session) => configured.TrySetResult(session);

        public override void OnConfigureFailed(CameraCaptureSession session) =>
            configured.TrySetException(new LinkException(LinkStatus.LinkError, "The camera session failed."));
    }
}
