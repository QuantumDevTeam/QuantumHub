using System.Collections.Concurrent;
using System.Text.Json;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.MobileCamera;

/// <summary>Телефон, как его описывает mobile.devices. Копия записи из qh.mobile: общий у них только JSON.</summary>
/// <param name="Id">Id.</param>
/// <param name="Name">Имя.</param>
/// <param name="Model">Модель.</param>
/// <param name="Online">В сети ли.</param>
/// <param name="Features">Что умеет.</param>
public sealed record PhoneInfo(string Id, string Name, string Model, bool Online, IReadOnlyList<string> Features);

/// <summary>Запрос camera.open.</summary>
/// <param name="Device">Id телефона.</param>
/// <param name="Camera">"back", "front" или id камеры. Пусто — из настроек.</param>
public sealed record CameraTarget(string Device, string? Camera = null);

/// <summary>Идущая съёмка. Ответ camera.open и camera.sessions, тело события mobile.camera.opened.</summary>
/// <param name="Device">Id телефона.</param>
/// <param name="DeviceName">Имя телефона.</param>
/// <param name="Camera">Id камеры на телефоне.</param>
/// <param name="Facing">back, front или external.</param>
/// <param name="Stream">Номер потока.</param>
/// <param name="Topic">Топик кадров JPEG.</param>
/// <param name="Width">Ширина кадра, как его отдаёт сенсор.</param>
/// <param name="Height">Высота кадра.</param>
/// <param name="Rotation">На сколько повернуть кадр по часовой, чтобы он стоял как телефон в портрете.</param>
/// <param name="Mirror">Фронтальная камера: картинку принято отражать.</param>
public sealed record CameraSession(string Device, string DeviceName, string Camera, string Facing, uint Stream, string Topic,
    int Width, int Height, int Rotation, bool Mirror);

/// <summary>
/// Камера телефона на ПК. Апп для qh.mobile: зовёт camera.start через mobile.call и отдаёт кадры общему окну
/// QuantumHub.MobileMirror. Другие плагины берут кадры из топика сессии, например будущая виртуальная веб-камера.
/// </summary>
[HubPlugin]
public sealed class MobileCameraPlugin : IHubPlugin, IUiProvider
{
    /// <summary>Съёмка началась. Тело: <see cref="CameraSession"/>.</summary>
    public const string OpenedTopic = "mobile.camera.opened";
    /// <summary>Съёмка закончилась. Тело: <see cref="CameraTarget"/>.</summary>
    public const string ClosedTopic = "mobile.camera.closed";

    private const string Link = "cap:mobile.link";
    private const string ViewOpenedTopic = "mobile.view.opened";
    private const string ViewClosedTopic = "mobile.view.closed";
    private const string ViewReadyTopic = "mobile.view.ready";

    private IPluginContext _context = null!;
    private CompanionProcess _viewer = null!;
    private readonly ConcurrentDictionary<string, CameraSession> _sessions = new();
    private readonly ConcurrentDictionary<string, byte> _starting = new();
    private volatile List<PhoneInfo> _phones = [];
    private string _status = string.Empty;
    private readonly ConcurrentDictionary<string, string> _lastCamera = new();

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _viewer = new CompanionProcess(Path.Combine(context.Paths.InstallDir, "companion", "QuantumHub.MobileMirror.exe"), context);

        HandleTray(context.Bus);
        context.Bus.Handle("camera.open", async (request, t) =>
        {
            var target = request.Payload.AsJson<CameraTarget>();
            if (string.IsNullOrEmpty(target?.Device)) throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Нужен id телефона.", "A phone id is required."));
            return HubPayload.Json(await OpenAsync(target.Device, target.Camera, showWindow: request.Source != "qh.mobile.viewer", t));
        });
        context.Bus.Handle("camera.close", async (request, _) =>
        {
            if (request.Payload.AsJson<CameraTarget>()?.Device is { Length: > 0 } device) await CloseAsync(device, tellPhone: true);
            return HubPayload.Empty;
        });
        context.Bus.Handle("camera.sessions", (_, _) => ValueTask.FromResult(HubPayload.Json(_sessions.Values.ToList())));
        // «Подключить» в окне или трее: камера была выключена, окно осталось.
        context.Bus.Handle("view.open", async (request, t) =>
        {
            if (request.Payload.AsJson<JsonElement>().TryGetProperty("key", out var key) && key.GetString() is { } device)
                await OpenAsync(device, _lastCamera.GetValueOrDefault(device), showWindow: true, t);
            return HubPayload.Empty;
        });

        // Кнопки окна, которые знает только этот апп.
        context.Bus.Handle("view.command", async (request, t) =>
        {
            var command = request.Payload.AsJson<JsonElement>();
            var device = command.GetProperty("key").GetString() ?? string.Empty;
            if (command.GetProperty("command").GetString() == "switch" && _sessions.TryGetValue(device, out var session))
                await OpenAsync(device, session.Facing == "front" ? "back" : "front", showWindow: true, t);
            return HubPayload.Empty;
        });

        // Кнопка на телефоне: «Камера на ПК».
        await context.Bus.SubscribeAsync("mobile.event", e =>
        {
            var phoneEvent = e.Payload.AsJson<JsonElement>();
            if (phoneEvent.GetProperty("topic").GetString() != "app.request") return;
            if (!phoneEvent.TryGetProperty("body", out var body) || body.ValueKind != JsonValueKind.Object) return;
            if (!body.TryGetProperty("feature", out var feature) || feature.GetString() != "camera") return;
            var camera = body.TryGetProperty("options", out var options) && options.ValueKind == JsonValueKind.Object &&
                         options.TryGetProperty("camera", out var c) ? c.GetString() : null;
            var device = phoneEvent.GetProperty("device").GetString() ?? string.Empty;
            _ = Task.Run(async () =>
            {
                try { await OpenAsync(device, camera, showWindow: true, CancellationToken.None); }
                catch (HubCallException ex) { context.Logger.Warning(ex.Message); }
            });
        }, token);

        context.Bus.Handle("view.close", async (request, _) =>
        {
            if (request.Payload.AsJson<JsonElement>().TryGetProperty("key", out var key) && key.GetString() is { } device)
                await CloseAsync(device, tellPhone: true);
            return HubPayload.Empty;
        });

        await context.Bus.SubscribeAsync(ViewReadyTopic, _ =>
        {
            foreach (var session in _sessions.Values) Publish(ViewOpenedTopic, View(session));
        }, token);
        await context.Bus.SubscribeAsync("mobile.stream.ended", e =>
        {
            var ended = e.Payload.AsJson<JsonElement>();
            var device = ended.GetProperty("device").GetString() ?? string.Empty;
            if (_sessions.TryGetValue(device, out var session) && session.Stream == ended.GetProperty("stream").GetUInt32())
                _ = CloseAsync(device, tellPhone: false);
        }, token);
        await context.Bus.SubscribeAsync("mobile.device.offline", e =>
        {
            if (e.Payload.AsJson<JsonElement>().GetProperty("id").GetString() is { } device) _ = CloseAsync(device, tellPhone: false);
            _ = RefreshPhonesAsync();
        }, token);
        await context.Bus.SubscribeAsync("mobile.device.online", e => { _ = RefreshPhonesAsync(); }, token);
        await RefreshPhonesAsync();
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        foreach (var device in _sessions.Keys) await CloseAsync(device, tellPhone: true);
        _viewer.Dispose();
    }

    private void Publish(string topic, object body) => _ = _context.Bus.PublishAsync(topic, HubPayload.Json(body));

    private async Task RefreshPhonesAsync()
    {
        try
        {
            _phones = (await _context.Bus.CallAsync(Link, "mobile.devices", timeout: TimeSpan.FromSeconds(5))).AsJson<List<PhoneInfo>>() ?? [];
        }
        catch (HubCallException)
        {
        }
    }

    private async Task<CameraSession> OpenAsync(string device, string? camera, bool showWindow, CancellationToken token)
    {
        camera = string.IsNullOrWhiteSpace(camera) ? _context.Config.Get("camera", "back") ?? "back" : camera;
        if (_sessions.TryGetValue(device, out var running))
        {
            if (running.Facing == camera || running.Camera == camera)
            {
                if (showWindow) _viewer.Ensure();
                return running;
            }
            await CloseAsync(device, tellPhone: true);
        }
        if (!_starting.TryAdd(device, 0))
            throw new HubCallException(StatusCode.FailedPrecondition, Loc.T("Телефон уже включает камеру.", "The phone is already starting the camera."));

        try
        {
            SetStatus(Loc.T("Жду камеру на телефоне…", "Waiting for the camera on the phone…"));
            var config = _context.Config;
            var (width, height) = Resolution(config.Get("resolution", "1280x720"));
            var reply = await _context.Bus.CallAsync(Link, "mobile.call", HubPayload.Json(new
            {
                device,
                method = "camera.start",
                body = new { camera, width, height, fps = (int)config.Get("fps", 30d), quality = (int)config.Get("quality", 75d) },
                timeoutSeconds = 100,
            }), TimeSpan.FromSeconds(110), token);

            var started = reply.AsJson<JsonElement>();
            var stream = started.GetProperty("stream").GetUInt32();
            var name = _phones.FirstOrDefault(p => p.Id == device)?.Name ?? device;
            var session = new CameraSession(device, name,
                started.GetProperty("camera").GetString() ?? camera,
                started.GetProperty("facing").GetString() ?? camera,
                stream, $"mobile.stream.{device}.{stream}",
                started.GetProperty("width").GetInt32(), started.GetProperty("height").GetInt32(),
                started.GetProperty("rotation").GetInt32(), started.GetProperty("mirror").GetBoolean());

            _sessions[device] = session;
            _lastCamera[device] = session.Facing;
            Publish(OpenedTopic, session);
            if (showWindow)
            {
                _viewer.Ensure();
                Publish(ViewOpenedTopic, View(session));
            }
            SetStatus(Loc.T($"Камера {name} включена", $"Camera of {name} is on"));
            return session;
        }
        catch (HubCallException ex)
        {
            SetStatus(ex.Message);
            throw;
        }
        finally
        {
            _starting.TryRemove(device, out _);
        }
    }

    private static (int Width, int Height) Resolution(string? value)
    {
        var parts = (value ?? string.Empty).Split('x');
        return parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h) ? (w, h) : (1280, 720);
    }

    private object View(CameraSession session) => new
    {
        owner = _context.Manifest.Id,
        key = session.Device,
        title = Loc.T($"Камера: {session.DeviceName}", $"Camera: {session.DeviceName}"),
        topic = session.Topic,
        width = session.Width,
        height = session.Height,
        // Веб-камера на столе стоит горизонтально: поворачиваем, только если пользователь так хочет.
        rotation = _context.Config.Get("rotate", false) ? session.Rotation : 0,
        mirror = session.Mirror && _context.Config.Get("mirrorFront", true),
        kind = "camera",
        commands = new[] { "switch" },
    };

    private async Task CloseAsync(string device, bool tellPhone)
    {
        if (!_sessions.TryRemove(device, out _)) return;
        Publish(ClosedTopic, new CameraTarget(device));
        Publish(ViewClosedTopic, new { owner = _context.Manifest.Id, key = device });
        SetStatus(Loc.T("Камера выключена", "Camera is off"));
        if (!tellPhone) return;
        try
        {
            await _context.Bus.CallAsync(Link, "mobile.call", HubPayload.Json(new { device, method = "camera.stop" }), TimeSpan.FromSeconds(5));
        }
        catch (HubCallException)
        {
        }
    }

    private void SetStatus(string status)
    {
        _status = status;
        _context.Ui.Set("status", status);
    }

    // #<UNRV>
    /// <summary>Телефоны в меню трея. Id строк те же, что у кнопок страницы, камера берётся из настроек.</summary>
    private void HandleTray(IHubBus bus)
    {
        bus.Handle(TrayMethods.Items, (_, _) => ValueTask.FromResult(HubPayload.Json(_phones
            .Where(phone => _sessions.ContainsKey(phone.Id) || phone.Online && phone.Features.Contains("camera"))
            .Select(phone => _sessions.ContainsKey(phone.Id)
                ? new { id = $"close:{phone.Id}", title = Loc.T($"Выключить: {phone.Name}", $"Turn off: {phone.Name}") }
                : new { id = $"open:{phone.Id}:{_context.Config.Get("camera", "back")}", title = Loc.T($"Включить камеру: {phone.Name}", $"Turn on the camera: {phone.Name}") }))));
        bus.Handle(TrayMethods.Run, (request, _) =>
        {
            OnUiEvent(new UiEvent { NodeId = request.Payload.AsProto<TrayRunRequest>().EntryId });
            return ValueTask.FromResult(HubPayload.Empty);
        });
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        var phones = _phones;
        _ = RefreshPhonesAsync();
        var cards = phones.Select(p =>
        {
            var running = _sessions.ContainsKey(p.Id);
            var canShoot = p.Online && p.Features.Contains("camera");
            var control = running
                ? Ui.Button($"close:{p.Id}", Loc.T("Выключить", "Turn off"))
                : Ui.Row(Ui.Button($"open:{p.Id}:back", Loc.T("Задняя", "Back"), accent: true), Ui.Button($"open:{p.Id}:front", Loc.T("Фронтальная", "Front")));
            return Ui.Card($"{(p.Online ? "●" : "○")} {p.Name}",
                p.Online ? canShoot ? p.Model : Loc.T("Обнови приложение на телефоне: эта версия не умеет камеру", "Update the phone app: this version has no camera") : Loc.T("Не в сети", "Offline"),
                canShoot || running ? control : null);
        }).ToArray();

        _context.Ui.Set("status", _status);
        yield return Ui.Page("main", Loc.T("Камера телефона", "Phone camera"), "E722",
            Ui.BoundText("status", "caption"),
            cards.Length == 0
                ? Ui.Info(Loc.T("Нет телефонов", "No phones"), Loc.T("Сначала сопряги телефон в плагине Mobile.", "Pair a phone in the Mobile plugin first."))
                : Ui.Stack(cards),
            Ui.Text(Loc.T("В первый раз телефон спросит разрешение на камеру. Если приложение не на экране, придёт уведомление: Android включает камеру только по действию человека.",
                "The first time, the phone asks for camera permission. If the app is not open, a notification appears: Android turns the camera on only after a person acts."), "caption"));
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        var parts = uiEvent.NodeId.Split(':');
        if (parts is ["open", var device, var camera])
        {
            _ = Task.Run(async () =>
            {
                try { await OpenAsync(device, camera, showWindow: true, CancellationToken.None); }
                catch (HubCallException) { }
            });
        }
        else if (parts is ["close", var target])
        {
            _ = CloseAsync(target, tellPhone: true);
        }
    }
}
