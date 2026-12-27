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
/// Служба связи. Держит соединение с ПК, пока телефон сопряжён: сама переподключается, как только телефон вернулся в
/// сеть, и сама находит ПК, если у него сменился адрес. Работает на переднем плане, иначе Android усыпит её через минуту после выключения экрана.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeConnectedDevice | ForegroundService.TypeMediaProjection | ForegroundService.TypeCamera)]
public sealed class LinkService : Service
{
    public const string ChannelId = "link";
    public const string AlertChannelId = "alerts";
    private const int NotificationId = 1;
    private const string StopAction = "com.quantumdevteam.quantumhub.STOP";
    private const string ReconnectAction = "com.quantumdevteam.quantumhub.RECONNECT";
    /// <summary>Сколько ждать ответа, проверяя связь после смены сети.</summary>
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(4);
    // #<UNRV>
    /// <summary>Сколько нажатие ждёт, пока связь вернётся.</summary>
    private static readonly TimeSpan ReconnectTimeout = TimeSpan.FromSeconds(10);

    private static readonly Lock Gate = new();
    private CancellationTokenSource? _cts;
    private IPhoneFeature[] _features = [];
    private WifiManager.WifiLock? _wifiLock;
    private bool _projecting;
    private bool _camera;
    private LinkConnection? _current;
    private readonly LinkRetry _retry = new();
    private NetworkWatcher? _network;

    // #<UNRV>
    private const string ClosedAction = "com.quantumdevteam.quantumhub.LINK_CLOSED";
    /// <summary>Уведомление службы уже показано, и система считает её работающей на виду.</summary>
    private bool _foreground;
    /// <summary>Пользователь смахнул уведомление о связи. До перезапуска службы оно не возвращается: связь от него не зависит.</summary>
    private bool _closed;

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
    public static void Start(Context context) => Run(context, new Intent(context, typeof(LinkService)));

    // #<UNRV>
    /// <summary>
    /// Работающей службе просто передаёт команду. Повторный StartForegroundService заставил бы её заново показать уведомление о связи,
    /// даже если его смахнули.
    /// </summary>
    private static void Run(Context context, Intent intent)
    {
        if (Current is { _foreground: true }) context.StartService(intent);
        else context.StartForegroundService(intent);
    }

    /// <summary>Останавливает службу.</summary>
    public static void Stop(Context context) =>
        context.StartService(new Intent(context, typeof(LinkService)).SetAction(StopAction));

    // #<UNRV>
    /// <summary>Рвёт связь, если она есть, и сразу подключается заново. Поднимает службу, если система её закрыла.</summary>
    public static void Reconnect(Context context) =>
        Run(context, new Intent(context, typeof(LinkService)).SetAction(ReconnectAction));

    // #<UNRV>
    /// <summary>Пульты на рабочем столе.</summary>
    internal PanelWidgets? Widgets { get; private set; }

    // #<UNRV>
    private NoticeFeature Notices => _features.OfType<NoticeFeature>().First();

    // #<UNRV>
    /// <summary>Пользователь поменял, что показывать в шторке.</summary>
    public void ApplyNoticeSettings() => Notices.ApplySettings();

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        CreateChannels(this);
        Current = this;
        _features = Features.Create(this);
        Widgets = new PanelWidgets(this);
        _network = new NetworkWatcher(this);
        _network.Joined += OnNetworkJoined;
        _network.LostAll += OnNetworkLost;
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == StopAction)
        {
            Shutdown();
            return StartCommandResult.NotSticky;
        }

        if (intent?.Action == ClosedAction && _foreground)
        {
            _closed = true;
            return StartCommandResult.Sticky;
        }

        if (!_foreground) UpdateForeground();
        lock (Gate)
        {
            if (_cts is null)
            {
                _cts = new CancellationTokenSource();
                var token = _cts.Token;
                _ = Task.Run(() => RunAsync(token));
                // #<UNRV>
                _ = Task.Run(() => FreezeWatch.RunAsync(this, token));
            }
        }

        if (intent?.Action is NoticeFeature.PressAction or NoticeFeature.ClosedAction) Notices.OnIntent(intent);
        if (intent?.Action == PanelWidgets.PressAction) Widgets?.OnPress(intent);
        if (intent?.Action == ReconnectAction) _ = Task.Run(() => Drop(_current));
        return StartCommandResult.Sticky;
    }

    public override void OnDestroy()
    {
        lock (Gate)
        {
            _cts?.Cancel();
            _cts = null;
        }
        _network?.Stop();
        _network = null;
        DetachFeatures();
        ReleaseWifi();
        if (Current == this) Current = null;
        Connected = false;
        SetStatus(Text.T("Служба остановлена", "Service stopped"));
        Widgets?.Dispose();
        Widgets = null;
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

    // #<UNRV>
    /// <summary>Ждёт связь с ПК: приложение могли запустить только что.</summary>
    /// <param name="timeout">Сколько ждать.</param>
    /// <returns>Служба со связью или <see langword="null"/>.</returns>
    public static async Task<LinkService?> WaitConnectedAsync(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (!Connected && DateTime.UtcNow < until) await Task.Delay(200);
        return Connected ? Current : null;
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
            .SetSmallIcon(Resource.Drawable.ic_notification)!
            // #<UNRV>
            .SetGroup(ChannelId)!
            .SetOngoing(true)!
            .SetOnlyAlertOnce(true)!
            .SetDeleteIntent(PendingIntent.GetService(this, 0, new Intent(this, typeof(LinkService)).SetAction(ClosedAction), PendingIntentFlags.Immutable))!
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

        _foreground = true;
    }

    private void Shutdown()
    {
        _foreground = false;
        _closed = false;
        lock (Gate)
        {
            _cts?.Cancel();
            _cts = null;
        }
        StopForeground(StopForegroundFlags.Remove);
        StopSelf();
    }

    // #<UNRV>
    /// <summary>Держит Wi-Fi бодрым, только пока связь есть: вдали от дома это зря тратило бы батарею.</summary>
    private void AcquireWifi()
    {
        lock (Gate)
        {
            if (_wifiLock is not null) return;
            var wifi = SystemServices.Get<WifiManager>(ApplicationContext!, WifiService);
            // Без этого Wi-Fi засыпает вместе с экраном, и кадры идут рывками.
            _wifiLock = wifi.CreateWifiLock(Build.VERSION.SdkInt >= BuildVersionCodes.Q ? Android.Net.WifiMode.FullLowLatency : Android.Net.WifiMode.FullHighPerf, "quantumhub");
            _wifiLock?.Acquire();
        }
    }

    // #<UNRV>
    private void ReleaseWifi()
    {
        lock (Gate)
        {
            _wifiLock?.Release();
            _wifiLock = null;
        }
    }

    // #<UNRV>
    /// <summary>Подключиться пора сейчас, а живая на вид связь требует проверки: за время сна она могла умереть.</summary>
    public void Check() => _ = Task.Run(async () =>
    {
        var link = _current;
        if (link is null)
        {
            _retry.Wake();
            return;
        }

        try
        {
            await link.CallAsync(LinkConnection.PingMethod, timeout: CheckTimeout);
        }
        catch (LinkException)
        {
            Drop(link);
        }
    });

    // #<UNRV>
    /// <summary>
    /// Дожидается живой связи. Прошивка могла заморозить приложение и закрыть его соединения: на вид связь есть, а запрос по ней пропал бы.
    /// </summary>
    /// <returns><see langword="false"/>, если связи нет и она не вернулась.</returns>
    public async Task<bool> EnsureLinkAsync()
    {
        var link = _current;
        if (link is { IsClosed: false })
        {
            try
            {
                await link.CallAsync(LinkConnection.PingMethod, timeout: CheckTimeout);
                return true;
            }
            catch (LinkException)
            {
                // Ниже подключимся заново.
            }
        }

        Drop(link);
        var until = DateTime.UtcNow + ReconnectTimeout;
        while (DateTime.UtcNow < until)
        {
            if (_current is { IsClosed: false } fresh && fresh != link) return true;
            await Task.Delay(100);
        }

        return false;
    }

    // #<UNRV>
    /// <summary>Закрывает соединение и пропускает паузу перед следующей попыткой.</summary>
    private void Drop(LinkConnection? link)
    {
        _retry.Wake();
        if (link is not null) _ = link.DisposeAsync();
    }

    // #<UNRV>
    private void OnNetworkJoined()
    {
        _retry.HasNetwork = true;
        Check();
    }

    // #<UNRV>
    /// <summary>Телефон унесли из дома: не ждём, пока связь отвалится сама.</summary>
    private void OnNetworkLost()
    {
        _retry.HasNetwork = false;
        _ = _current?.DisposeAsync();
    }

    // #<UNRV>
    private async Task RunAsync(CancellationToken token)
    {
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
            var problem = Text.T($"Связь с {hub.HubName} прервалась", $"The link to {hub.HubName} was lost");
            try
            {
                SetStatus(Text.T($"Подключаюсь к {hub.HubName}…", $"Connecting to {hub.HubName}…"));
                (link, var welcome, var actual) = await HubFinder.OpenAsync(hub, deviceId, AppStore.Device(this), l =>
                {
                    DetachFeatures();
                    foreach (var feature in _features) feature.Attach(l);
                    l.EventReceived += (topic, payload) => HubEvent?.Invoke(topic, payload);
                }, token);

                // Пока подключались, пользователь мог забыть этот ПК.
                token.ThrowIfCancellationRequested();
                if (actual != hub) AppStore.SaveHub(this, actual);
                AcquireWifi();
                Connected = true;
                _current = link;
                _retry.Reset();
                SetStatus(Text.T($"Подключено к {welcome.HubName}", $"Connected to {welcome.HubName}"), log: true);
                using (token.Register(() => _ = link.DisposeAsync()))
                    await link.Closed;
            }
            catch (LinkException ex) when (ex.Status == LinkStatus.LinkDenied)
            {
                Forget(Text.T("ПК забыл этот телефон. Сопряги его заново.", "The PC forgot this phone. Pair it again."));
                return;
            }
            catch (HubIdentityException)
            {
                // В чужой сети по домашнему адресу может оказаться чужой ПК. Забывать из-за этого свой нельзя.
                problem = Text.T($"По адресу {hub.Host} не {hub.HubName}. Если ключ ПК менялся, забудь его и сопряги заново.",
                    $"{hub.Host} is not {hub.HubName}. If the PC key changed, forget the PC and pair again.");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Android.Util.Log.Warn("QuantumHub", ex.ToString());
                problem = Text.T($"{hub.HubName} не отвечает. Пробую снова.", $"{hub.HubName} does not answer. Trying again.");
            }
            finally
            {
                Connected = false;
                _current = null;
                DetachFeatures();
                ReleaseWifi();
                if (link is not null) await link.DisposeAsync();
            }

            if (token.IsCancellationRequested) return;
            SetStatus(_retry.HasNetwork ? problem : Text.T("Нет Wi-Fi. Подключусь сам, когда вернёшься в сеть.", "No Wi-Fi. Will connect when you are back on the network."), log: true);
            try
            {
                await _retry.WaitAsync(token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    // #<UNRV>
    /// <summary>Отключает функции от соединения. Сбой одной не должен останавливать переподключение.</summary>
    private void DetachFeatures()
    {
        foreach (var feature in _features)
        {
            try { feature.Detach(); }
            catch (Exception ex) { Android.Util.Log.Warn("QuantumHub", ex.ToString()); }
        }
    }

    private void Forget(string status)
    {
        AppStore.SaveHub(this, null);
        SetStatus(status, log: true);
        Shutdown();
    }

    /// <param name="status">Что показать.</param>
    /// <param name="log">Записать в ленту. Промежуточные «подключаюсь» её только засоряли бы.</param>
    private void SetStatus(string status, bool log = false)
    {
        Status = status;
        if (log) FeedActivity.Feed.Add(new FeedEntry(DateTimeOffset.Now, status));
        if (Current == this && _cts is not null && !_closed)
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
        NoticeFeature.CreateChannels(manager);
    }
}

/// <summary>Тексты на языке телефона.</summary>
internal static class Text
{
    private static readonly bool Russian = Java.Util.Locale.Default.Language == "ru";

    public static string T(string ru, string en) => Russian ? ru : en;
}
