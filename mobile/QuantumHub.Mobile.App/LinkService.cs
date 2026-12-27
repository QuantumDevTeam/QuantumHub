using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net.Wifi;
using Android.OS;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;

using OperationCanceledException = System.OperationCanceledException;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Служба связи. Держит соединение с ПК, пока телефон сопряжён: сама переподключается, сама находит ПК, если у него
/// сменился адрес. Работает на переднем плане, иначе Android усыпит её через минуту после выключения экрана.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeConnectedDevice | ForegroundService.TypeMediaProjection | ForegroundService.TypeCamera)]
public sealed class LinkService : Service
{
    public const string ChannelId = "link";
    public const string AlertChannelId = "alerts";
    private const int NotificationId = 1;
    private const string StopAction = "com.quantumdevteam.quantumhub.STOP";

    private static readonly Lock Gate = new();
    private CancellationTokenSource? _cts;
    private IPhoneFeature[] _features = [];
    private WifiManager.WifiLock? _wifiLock;
    private bool _projecting;
    private bool _camera;
    private LinkConnection? _current;

    /// <summary>Работающая служба.</summary>
    public static LinkService? Current { get; private set; }

    /// <summary>Что показать пользователю.</summary>
    public static string Status { get; private set; } = string.Empty;

    /// <summary>Есть ли сейчас связь с ПК.</summary>
    public static bool Connected { get; private set; }

    /// <summary>Поменялся <see cref="Status"/>. Вызывается не на главном потоке.</summary>
    public static event Action? StatusChanged;

    /// <summary>Событие от хаба: топик и тело. Вызывается не на главном потоке.</summary>
    public static event Action<string, LinkPayload>? HubEvent;

    /// <summary>Запускает службу.</summary>
    public static void Start(Context context) =>
        context.StartForegroundService(new Intent(context, typeof(LinkService)));

    /// <summary>Останавливает службу.</summary>
    public static void Stop(Context context) =>
        context.StartService(new Intent(context, typeof(LinkService)).SetAction(StopAction));

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        CreateChannels(this);
        Current = this;
        _features = Features.Create(this);
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == StopAction)
        {
            Shutdown();
            return StartCommandResult.NotSticky;
        }

        UpdateForeground();
        lock (Gate)
        {
            if (_cts is null)
            {
                _cts = new CancellationTokenSource();
                var token = _cts.Token;
                AcquireWifi();
                _ = Task.Run(() => RunAsync(token));
            }
        }
        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        lock (Gate)
        {
            _cts?.Cancel();
            _cts = null;
        }
        foreach (var feature in _features) feature.Detach();
        _wifiLock?.Release();
        _wifiLock = null;
        if (Current == this) Current = null;
        Connected = false;
        SetStatus(Text.T("Служба остановлена", "Service stopped"));
        base.OnDestroy();
    }

    /// <summary>Зовёт метод хаба: пульты и всё, что qh.mobile даёт телефону.</summary>
    /// <exception cref="LinkException">Нет связи или хаб отказал.</exception>
    public async Task<LinkPayload> CallHubAsync(string method, object? body = null, CancellationToken token = default)
    {
        var link = _current;
        if (link is null || link.IsClosed) throw new LinkException(Protocol.Proto.LinkStatus.LinkError, Text.T("Нет связи с ПК", "No link to the PC"));
        return await link.CallAsync(method, body is null ? LinkPayload.Empty : LinkPayload.Json(body), TimeSpan.FromSeconds(20), token);
    }

    /// <summary>
    /// Просит ПК что-то сделать с телефоном: «покажи экран», «включи камеру». Решает и делает плагин на ПК, телефон
    /// только сообщает о желании. Плагины ловят это как mobile.event с топиком app.request.
    /// </summary>
    /// <returns><see langword="false"/>, если связи с ПК нет.</returns>
    public bool RequestOnPc(string feature, object? options = null)
    {
        var link = _current;
        if (link is null || link.IsClosed) return false;
        try
        {
            link.Publish("app.request", LinkPayload.Json(new { feature, options }));
            return true;
        }
        catch (LinkException)
        {
            return false;
        }
    }

    /// <summary>
    /// Включает или выключает тип mediaProjection у службы. Android 14+ требует его, пока идёт запись экрана, и
    /// разрешает только после согласия пользователя.
    /// </summary>
    public void SetProjecting(bool projecting)
    {
        _projecting = projecting;
        UpdateForeground();
    }

    /// <summary>
    /// Включает или выключает тип camera. Включить его Android 14+ разрешает, только пока приложение на экране; потом
    /// камера работает и в фоне.
    /// </summary>
    public void SetCamera(bool camera)
    {
        _camera = camera;
        UpdateForeground();
    }

    private void UpdateForeground()
    {
        var notification = new Notification.Builder(this, ChannelId)
            .SetContentTitle("QuantumHub")!
            .SetContentText(Status.Length > 0 ? Status : Text.T("Связь с ПК", "Link to the PC"))!
            .SetSmallIcon(Resource.Mipmap.appicon)!
            .SetOngoing(true)!
            .SetContentIntent(PendingIntent.GetActivity(this, 0, new Intent(this, typeof(MainActivity)), PendingIntentFlags.Immutable))!
            .Build()!;

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
        {
            var type = ForegroundService.TypeConnectedDevice;
            if (_projecting) type |= ForegroundService.TypeMediaProjection;
            // Этот тип появился только в Android 11.
            if (_camera && Build.VERSION.SdkInt >= BuildVersionCodes.R) type |= ForegroundService.TypeCamera;
            StartForeground(NotificationId, notification, type);
        }
        else
        {
            StartForeground(NotificationId, notification);
        }
    }

    private void Shutdown()
    {
        lock (Gate)
        {
            _cts?.Cancel();
            _cts = null;
        }
        StopForeground(StopForegroundFlags.Remove);
        StopSelf();
    }

    private void AcquireWifi()
    {
        if (_wifiLock is not null) return;
        var wifi = SystemServices.Get<WifiManager>(ApplicationContext!, WifiService);
        // Без этого Wi-Fi засыпает вместе с экраном, и кадры идут рывками.
        _wifiLock = wifi?.CreateWifiLock(Build.VERSION.SdkInt >= BuildVersionCodes.Q ? Android.Net.WifiMode.FullLowLatency : Android.Net.WifiMode.FullHighPerf, "quantumhub");
        _wifiLock?.Acquire();
    }

    private async Task RunAsync(CancellationToken token)
    {
        var backoff = TimeSpan.FromSeconds(2);
        var deviceId = AppStore.DeviceId(this);
        while (!token.IsCancellationRequested)
        {
            var hub = AppStore.Hub(this);
            if (hub is null)
            {
                SetStatus(Text.T("Телефон не сопряжён с ПК", "The phone is not paired"));
                Shutdown();
                return;
            }

            LinkConnection? link = null;
            try
            {
                SetStatus(Text.T($"Подключаюсь к {hub.HubName} ({hub.Host})…", $"Connecting to {hub.HubName} ({hub.Host})…"));
                (link, var welcome) = await PhoneLink.OpenAsync(hub, deviceId, AppStore.Device(this), l =>
                {
                    foreach (var feature in _features) feature.Attach(l);
                    l.EventReceived += (topic, payload) => HubEvent?.Invoke(topic, payload);
                }, token);

                Connected = true;
                _current = link;
                backoff = TimeSpan.FromSeconds(2);
                SetStatus(Text.T($"Подключено к {welcome.HubName}", $"Connected to {welcome.HubName}"));
                using (token.Register(() => _ = link.DisposeAsync()))
                    await link.Closed;
            }
            catch (HubIdentityException)
            {
                Forget(Text.T("Ключ ПК изменился. Сопряги телефон заново.", "The PC key changed. Pair the phone again."));
                return;
            }
            catch (LinkException ex) when (ex.Status == LinkStatus.LinkDenied)
            {
                Forget(Text.T("ПК забыл этот телефон. Сопряги его заново.", "The PC forgot this phone. Pair it again."));
                return;
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                SetStatus(Text.T($"Нет связи с {hub.HubName}: {ex.Message}", $"No link to {hub.HubName}: {ex.Message}"));
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                Connected = false;
                _current = null;
                foreach (var feature in _features) feature.Detach();
                if (link is not null) await link.DisposeAsync();
            }

            if (token.IsCancellationRequested) return;
            await FindMovedHubAsync(hub, token);
            try
            {
                await Task.Delay(backoff, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, 30));
        }
    }

    /// <summary>Роутер мог выдать ПК другой адрес. Тот же хаб узнаётся по id, а доверие всё равно даёт отпечаток.</summary>
    private async Task FindMovedHubAsync(PairedHub hub, CancellationToken token)
    {
        try
        {
            var found = await LinkDiscovery.FindAsync(TimeSpan.FromSeconds(1.5), token);
            var same = found.FirstOrDefault(h => h.HubId == hub.HubId);
            if (same is not null && (same.Host != hub.Host || same.Port != hub.Port))
                AppStore.SaveHub(this, hub with { Host = same.Host, Port = same.Port });
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or OperationCanceledException)
        {
        }
    }

    private void Forget(string status)
    {
        AppStore.SaveHub(this, null);
        SetStatus(status);
        Shutdown();
    }

    private void SetStatus(string status)
    {
        Status = status;
        if (Current == this && _cts is not null)
        {
            try { UpdateForeground(); } catch (Java.Lang.Exception) { }
        }
        StatusChanged?.Invoke();
    }

    /// <summary>Каналы уведомлений: тихий для службы и громкий для просьб с ПК.</summary>
    public static void CreateChannels(Context context)
    {
        var manager = SystemServices.Get<NotificationManager>(context, NotificationService);
        manager.CreateNotificationChannel(new NotificationChannel(ChannelId, Text.T("Связь с ПК", "Link to the PC"), NotificationImportance.Low));
        manager.CreateNotificationChannel(new NotificationChannel(AlertChannelId, Text.T("Просьбы с ПК", "Requests from the PC"), NotificationImportance.High));
    }
}

/// <summary>Тексты на языке телефона.</summary>
internal static class Text
{
    private static readonly bool Russian = Java.Util.Locale.Default.Language == "ru";

    public static string T(string ru, string en) => Russian ? ru : en;
}
