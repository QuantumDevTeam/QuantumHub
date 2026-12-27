using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;

namespace QuantumHub.Plugin.Mobile;

/// <summary>Телефон для других плагинов. Ответ mobile.devices и тело событий mobile.device.*.</summary>
/// <param name="Id">Id телефона: им он называется в mobile.call и в топиках потоков.</param>
/// <param name="Name">Имя.</param>
/// <param name="Model">Модель.</param>
/// <param name="Os">Версия Android.</param>
/// <param name="AppVersion">Версия приложения.</param>
/// <param name="Online">Подключён ли сейчас.</param>
/// <param name="Features">Что умеет: screen, device.info и так далее. Известно, только пока он в сети.</param>
/// <param name="Address">Адрес в сети.</param>
/// <param name="LastSeen">Когда был в сети.</param>
public sealed record MobileDevice(string Id, string Name, string Model, string Os, string AppVersion, bool Online,
    IReadOnlyList<string> Features, string? Address, DateTimeOffset? LastSeen);

/// <summary>Запрос mobile.call.</summary>
/// <param name="Device">Id телефона.</param>
/// <param name="Method">Метод на телефоне.</param>
/// <param name="Body">Тело в JSON.</param>
/// <param name="TimeoutSeconds">Сколько ждать. Если телефон спрашивает пользователя, ждать надо дольше обычного.</param>
public sealed record MobileCall(string Device, string Method, JsonElement? Body = null, double? TimeoutSeconds = null);

/// <summary>Ответ mobile.status.</summary>
/// <param name="Port">Порт TCP, 0 — сервер не запущен.</param>
/// <param name="HubName">Имя на телефоне.</param>
/// <param name="Fingerprint">Начало отпечатка сертификата.</param>
/// <param name="Addresses">Адреса компьютера в сети.</param>
public sealed record MobileStatus(int Port, string HubName, string Fingerprint, IReadOnlyList<string> Addresses);

/// <summary>Запрос mobile.forget.</summary>
/// <param name="Device">Id телефона.</param>
public sealed record MobileForget(string Device);

/// <summary>Событие mobile.event: телефон что-то сообщил.</summary>
/// <param name="Device">Id телефона.</param>
/// <param name="Topic">Топик на телефоне.</param>
/// <param name="Body">Тело, если это JSON.</param>
public sealed record MobileEvent(string Device, string Topic, JsonElement? Body);

/// <summary>Событие mobile.stream.ended.</summary>
/// <param name="Device">Id телефона.</param>
/// <param name="Stream">Номер потока.</param>
public sealed record MobileStreamEnded(string Device, uint Stream);

/// <summary>
/// Ядро связи с телефоном. Само ничего с телефоном не делает: держит соединения, сопрягает и даёт другим плагинам
/// звать методы телефона и получать его события и потоки. Что именно делать, решают плагины-аппы, например qh.mobile.screen.
/// </summary>
[HubPlugin]
public sealed class MobilePlugin : IHubPlugin, IUiProvider
{
    /// <summary>Топик подключения телефона. Тело: <see cref="MobileDevice"/>.</summary>
    public const string OnlineTopic = "mobile.device.online";
    /// <summary>Топик отключения телефона. Тело: <see cref="MobileDevice"/>.</summary>
    public const string OfflineTopic = "mobile.device.offline";
    /// <summary>Топик событий телефона. Тело: <see cref="MobileEvent"/>.</summary>
    public const string EventTopic = "mobile.event";
    /// <summary>Конец потока. Тело: <see cref="MobileStreamEnded"/>.</summary>
    public const string StreamEndedTopic = "mobile.stream.ended";
    // #<UNRV>
    /// <summary>Откуда телефон качает приложение: всегда последний релиз. Та же ссылка лежит в install-qr.png.</summary>
    public const string AppUrl = "https://github.com/QuantumDevTeam/QuantumHub/releases/latest/download/QuantumHub-Android.apk";

    private const string NotifyKey = "qh.mobile.pair";
    private const double MaxCallSeconds = 300;

    private IPluginContext _context = null!;
    private HubIdentity _identity = null!;
    private DeviceStore _store = null!;
    private MobileServer? _server;
    private PhonePanels _panels = null!;
    private PhoneNotices _notices = null!;
    private PhoneLinks _links = null!;
    private readonly SemaphoreSlim _restart = new(1, 1);
    private readonly Lock _gate = new();
    private (PairingRequest Request, TaskCompletionSource<bool> Decision)? _pending;
    private string _status = string.Empty;

    /// <summary>Топик потока телефона.</summary>
    /// <param name="device">Id телефона.</param>
    /// <param name="stream">Номер потока.</param>
    public static string StreamTopic(string device, uint stream) => $"mobile.stream.{device}.{stream}";

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _identity = HubIdentity.LoadOrCreate(context.Paths.DataDir, HubName());
        _store = new DeviceStore(context.Paths.DataDir);
        _panels = new PhonePanels(context.Bus, () => _server?.Sessions ?? []);
        await _panels.AttachAsync(token);
        _notices = new PhoneNotices(context.Bus, () => _server?.Sessions ?? []);
        await _notices.AttachAsync(token);
        _links = new PhoneLinks(context.Logger);

        context.Bus.Handle("mobile.devices", (_, _) => ValueTask.FromResult(HubPayload.Json(Devices())));
        context.Bus.Handle("mobile.status", (_, _) => ValueTask.FromResult(HubPayload.Json(new MobileStatus(
            _server?.Port ?? 0, HubName(), LinkSecurity.Pretty(_identity.Fingerprint), LocalAddresses().ToList()))));
        context.Bus.Handle("mobile.call", CallAsync);
        context.Bus.Handle("mobile.forget", async (request, _) =>
        {
            var forget = request.Payload.AsJson<MobileForget>();
            if (string.IsNullOrEmpty(forget?.Device)) throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Нужен id телефона.", "A phone id is required."));
            await ForgetAsync(forget.Device);
            return HubPayload.Empty;
        });

        await context.Bus.SubscribeAsync("notify.action", e =>
        {
            var click = e.Payload.AsJson<JsonElement>();
            if (click.TryGetProperty("key", out var key) && key.GetString() == NotifyKey && click.TryGetProperty("action", out var action))
                Decide(action.GetString() == "accept");
        }, token);

        context.Config.Changed += key =>
        {
            if (key is "port" or "hubName" or "discovery") _ = RestartAsync();
        };

        await RestartAsync();
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        Decide(false);
        if (_server is not null) await _server.DisposeAsync();
        _identity.Dispose();
    }

    private string HubName()
    {
        var name = _context.Config.Get("hubName", string.Empty);
        return string.IsNullOrWhiteSpace(name) ? Environment.MachineName : name.Trim();
    }

    private async Task RestartAsync()
    {
        await _restart.WaitAsync();
        try
        {
            if (_server is not null) await _server.DisposeAsync();
            _server = null;

            var port = (int)_context.Config.Get("port", (double)LinkDiscovery.DefaultPort);
            var server = new MobileServer(new MobileServerOptions
            {
                Port = port,
                DiscoveryPort = _context.Config.Get("discovery", true) ? LinkDiscovery.DiscoveryPort : null,
                HubName = HubName(),
                HubVersion = _context.Manifest.Version,
            }, _identity, _store)
            {
                ApprovePairing = AskUserAsync,
                ConfigureSession = (link, device) =>
                {
                    _panels.Configure(link, device);
                    _notices.Configure(link, device);
                    _links.Configure(link);
                },
            };
            server.DeviceOnline += session => Publish(OnlineTopic, HubPayload.Json(ToDevice(session.Id, session)));
            server.DeviceOffline += session =>
            {
                Publish(OfflineTopic, HubPayload.Json(ToDevice(session.Id, null)));
                RefreshUi();
            };
            server.DeviceOnline += _notices.Restore;
            server.DeviceOnline += _ => RefreshUi();
            server.DevicePaired += _ => RefreshUi();
            server.EventReceived += (session, topic, payload) => Publish(EventTopic, HubPayload.Json(new MobileEvent(session.Id, topic,
                payload.ContentType == LinkPayload.JsonType && !payload.IsEmpty ? JsonSerializer.Deserialize<JsonElement>(payload.Data.Span) : null)));
            server.StreamReceived += (session, stream, payload, end) =>
            {
                if (!payload.IsEmpty) Publish(StreamTopic(session.Id, stream), new HubPayload(payload.ContentType, payload.Data));
                if (end) Publish(StreamEndedTopic, HubPayload.Json(new MobileStreamEnded(session.Id, stream)));
            };

            try
            {
                server.Start();
                _server = server;
                _status = Loc.T($"Слушаю порт {server.Port}", $"Listening on port {server.Port}");
                _context.Logger.Info(_status);
            }
            catch (SocketException ex)
            {
                await server.DisposeAsync();
                _status = Loc.T($"Порт {port} занят: {ex.Message}", $"Port {port} is busy: {ex.Message}");
                _context.Logger.Error(_status, ex);
            }
        }
        finally
        {
            _restart.Release();
        }
        RefreshUi();
    }

    private void Publish(string topic, HubPayload payload) => _ = _context.Bus.PublishAsync(topic, payload);

    private List<MobileDevice> Devices() => _store.All.Select(d => ToDevice(d.Id, _server?.Session(d.Id))).ToList();

    private MobileDevice ToDevice(string id, DeviceSession? session)
    {
        var stored = _store.Find(id);
        var info = session?.Info;
        return new MobileDevice(id,
            info?.Name is { Length: > 0 } name ? name : stored?.Name ?? id,
            info?.Model is { Length: > 0 } model ? model : stored?.Model ?? string.Empty,
            info?.Os ?? string.Empty,
            info?.AppVersion ?? string.Empty,
            session is not null,
            info?.Features.ToList() ?? [],
            session?.Address,
            session is not null ? DateTimeOffset.UtcNow : stored?.LastSeen);
    }

    private async ValueTask<HubPayload> CallAsync(HubRequest request, CancellationToken token)
    {
        var call = request.Payload.AsJson<MobileCall>();
        if (string.IsNullOrEmpty(call?.Device) || string.IsNullOrEmpty(call.Method))
            throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Нужны телефон и метод.", "A phone and a method are required."));
        // Методы связи — дело ядра. Аппы зовут только методы самого телефона.
        if (call.Method.StartsWith("link.", StringComparison.Ordinal))
            throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Методы link.* служебные.", "link.* methods are internal."));

        var session = _server?.Session(call.Device)
                      ?? throw new HubCallException(StatusCode.Unavailable, Loc.T("Телефон не в сети.", "The phone is offline."));
        var body = call.Body is { } element ? new LinkPayload(LinkPayload.JsonType, JsonSerializer.SerializeToUtf8Bytes(element)) : LinkPayload.Empty;
        var timeout = TimeSpan.FromSeconds(Math.Clamp(call.TimeoutSeconds ?? 30, 1, MaxCallSeconds));
        try
        {
            var reply = await session.Link.CallAsync(call.Method, body, timeout, token);
            return reply.IsEmpty ? HubPayload.Empty : new HubPayload(reply.ContentType, reply.Data);
        }
        catch (LinkException ex)
        {
            throw new HubCallException(ex.Status switch
            {
                LinkStatus.LinkNotFound => StatusCode.NotFound,
                LinkStatus.LinkTimeout => StatusCode.Timeout,
                LinkStatus.LinkInvalid => StatusCode.InvalidArgument,
                LinkStatus.LinkDenied or LinkStatus.LinkBusy => StatusCode.FailedPrecondition,
                _ => session.Link.IsClosed ? StatusCode.Unavailable : StatusCode.Internal,
            }, ex.Message);
        }
    }

    private async Task ForgetAsync(string device)
    {
        if (_server is not null) await _server.ForgetAsync(device);
        else _store.Remove(device);
        RefreshUi();
    }

    /// <summary>Спрашивает пользователя: окошком, если есть уведомления, и на странице плагина.</summary>
    private async Task<bool> AskUserAsync(PairingRequest request, CancellationToken token)
    {
        if (!_context.Config.Get("allowPairing", true)) return false;

        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate) _pending = (request, decision);
        RefreshUi();
        _context.Logger.Info(Loc.T($"Телефон {request.Name} ({request.Address}) просит сопряжения, код {request.Code}",
            $"Phone {request.Name} ({request.Address}) asks to pair, code {request.Code}"));

        try
        {
            await _context.Bus.CallAsync("cap:ui.notifications", "notify.show", HubPayload.Json(new
            {
                key = NotifyKey,
                title = Loc.T($"Подключить {request.Name}?", $"Connect {request.Name}?"),
                subtitle = Loc.T($"Код {request.Code}. Совпадает с телефоном?", $"Code {request.Code}. Does it match the phone?"),
                actions = new[] { new { id = "accept", label = Loc.T("Подключить", "Connect") }, new { id = "reject", label = Loc.T("Нет", "No") } },
                durationSeconds = 110,
                capture = _context.Config.Get("noticeCapture", "default"),
            }), TimeSpan.FromSeconds(5), token);
        }
        catch (HubCallException)
        {
            // Уведомлений нет: подтвердить можно на странице плагина.
        }

        try
        {
            return await decision.Task.WaitAsync(token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            lock (_gate)
            {
                if (_pending?.Decision == decision) _pending = null;
            }
            _ = _context.Bus.CallAsync("cap:ui.notifications", "notify.hide", HubPayload.Json(new { key = NotifyKey })).AsTask()
                .ContinueWith(_ => { }, TaskScheduler.Default);
            RefreshUi();
        }
    }

    private void Decide(bool accept)
    {
        TaskCompletionSource<bool>? decision;
        lock (_gate) decision = _pending?.Decision;
        decision?.TrySetResult(accept);
    }

    private void RefreshUi()
    {
        var ui = _context.Ui;
        ui.Set("status", _status);
        ui.Set("address", _server is null ? "—" : string.Join(", ", LocalAddresses().Select(a => $"{a}:{_server.Port}")));
        ui.Set("hubName", HubName());
        ui.Set("appUrl", AppUrl);
        ui.Set("fingerprint", LinkSecurity.Pretty(_identity.Fingerprint));

        PairingRequest? pending;
        lock (_gate) pending = _pending?.Request;
        ui.Set("pairing", pending is null
            ? Loc.T("Запросов нет. Открой приложение на телефоне и выбери этот компьютер.", "No requests. Open the app on the phone and pick this PC.")
            : Loc.T($"{pending.Name} ({pending.Model}, {pending.Address}) просит подключиться. Код: {pending.Code}",
                $"{pending.Name} ({pending.Model}, {pending.Address}) asks to connect. Code: {pending.Code}"));

        var devices = Devices();
        ui.Set("devices", devices.Count == 0
            ? Loc.T("Пока ни одного.", "None yet.")
            : string.Join(Environment.NewLine, devices.Select(d => $"{(d.Online ? "●" : "○")} {d.Name} {d.Model} {(d.Online ? d.Address : string.Empty)}".TrimEnd())));
    }

    private static IEnumerable<string> LocalAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address)
                            && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                .Select(a => a.Address.ToString())
                .Distinct()
                .ToList();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        RefreshUi();
        var devices = Devices().Select(d => Ui.Card($"{(d.Online ? "●" : "○")} {d.Name}",
            string.Join(" · ", new[] { d.Model, d.Os, d.Online ? d.Address : null }.Where(s => !string.IsNullOrEmpty(s))),
            Ui.Button($"forget:{d.Id}", Loc.T("Забыть", "Forget")))).ToArray();

        yield return Ui.Page("main", Loc.T("Телефоны", "Phones"), "E8EA",
            Ui.BoundText("status", "caption"),
            Ui.KeyValue(Loc.T("Адрес", "Address"), "address"),
            Ui.KeyValue(Loc.T("Имя на телефоне", "Name on the phone"), "hubName"),
            Ui.KeyValue(Loc.T("Отпечаток", "Fingerprint"), "fingerprint"),
            Ui.Card(Loc.T("Сопряжение", "Pairing"), Loc.T("Сверь код с экраном телефона и только потом подключай.", "Compare the code with the phone screen before connecting.")),
            Ui.BoundText("pairing"),
            Ui.Row(Ui.Button("pair.accept", Loc.T("Подключить", "Connect"), accent: true), Ui.Button("pair.reject", Loc.T("Отклонить", "Decline"))),
            Ui.Text(Loc.T("Сопряжённые телефоны", "Paired phones"), "subtitle"),
            devices.Length == 0 ? Ui.Text(Loc.T("Пока ни одного.", "None yet.")) : Ui.Stack(devices),
            // #<UNRV>
            Ui.Text(Loc.T("Приложение для телефона", "Phone app"), "subtitle"),
            Ui.Text(Loc.T("Наведи камеру телефона на код: скачается установщик QuantumHub для Android. Телефон спросит, можно ли ставить приложения из браузера, это нужно разрешить один раз.",
                "Point the phone camera at the code to download QuantumHub for Android. The phone asks whether the browser may install apps, allow it once.")),
            Ui.Icon("install-qr.png", 200),
            Ui.Copy("appUrl"),
            Ui.Info(Loc.T("Если телефон не находит ПК", "If the phone cannot find the PC"),
                Loc.T("Оба устройства должны быть в одной сети, а брандмауэр Windows должен пропускать QuantumHub (частная сеть). Адрес можно ввести на телефоне вручную.",
                    "Both devices must be on the same network, and Windows Firewall must allow QuantumHub (private network). The address can be typed on the phone.")),
            Ui.Live("live", 3000));
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        switch (uiEvent.NodeId)
        {
            case "pair.accept":
                Decide(true);
                break;
            case "pair.reject":
                Decide(false);
                break;
            case "live" when uiEvent.Event != "closed":
                RefreshUi();
                break;
            default:
                if (uiEvent.NodeId.StartsWith("forget:", StringComparison.Ordinal)) _ = ForgetAsync(uiEvent.NodeId["forget:".Length..]);
                break;
        }
    }
}
