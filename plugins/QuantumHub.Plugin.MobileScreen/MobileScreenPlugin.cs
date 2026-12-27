using System.Collections.Concurrent;
using System.Text.Json;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.MobileScreen;

/// <summary>Телефон, как его описывает mobile.devices. Копия записи из qh.mobile: общий у них только JSON.</summary>
/// <param name="Id">Id.</param>
/// <param name="Name">Имя.</param>
/// <param name="Model">Модель.</param>
/// <param name="Online">В сети ли.</param>
/// <param name="Features">Что умеет.</param>
public sealed record PhoneInfo(string Id, string Name, string Model, bool Online, IReadOnlyList<string> Features);

/// <summary>Идущий показ экрана. Тело событий mobile.screen.opened и ответа screen.sessions.</summary>
/// <param name="Device">Id телефона.</param>
/// <param name="DeviceName">Имя телефона для заголовка окна.</param>
/// <param name="Stream">Номер потока на телефоне.</param>
/// <param name="Topic">Топик, в котором идут кадры.</param>
/// <param name="Width">Ширина кадра на старте. Повернуть телефон можно: размер есть в каждом кадре.</param>
/// <param name="Height">Высота кадра на старте.</param>
/// <param name="ContentType">Формат кадров, сейчас image/jpeg.</param>
/// <param name="AudioTopic">Топик звука телефона или <see langword="null"/>, если телефон его не отдаёт.</param>
/// <param name="AudioFormat">Формат звука, например audio/pcm;rate=48000;channels=2;bits=16.</param>
public sealed record MirrorSession(string Device, string DeviceName, uint Stream, string Topic, int Width, int Height, string ContentType,
    string? AudioTopic = null, string? AudioFormat = null);

/// <summary>Запросы screen.open и screen.close.</summary>
/// <param name="Device">Id телефона.</param>
public sealed record MirrorTarget(string Device);

/// <summary>
/// Экран телефона в окне на ПК. Апп для qh.mobile: сам с телефоном не говорит, а зовёт screen.start через mobile.call и
/// отдаёт кадры внешней части QuantumHub.MobileMirror.
/// </summary>
[HubPlugin]
public sealed class MobileScreenPlugin : IHubPlugin, IUiProvider
{
    /// <summary>Показ начался. Тело: <see cref="MirrorSession"/>.</summary>
    public const string OpenedTopic = "mobile.screen.opened";
    /// <summary>Показ закончился. Тело: <see cref="MirrorTarget"/>.</summary>
    public const string ClosedTopic = "mobile.screen.closed";

    private const string Link = "cap:mobile.link";
    private const string ViewOpenedTopic = "mobile.view.opened";
    private const string ViewClosedTopic = "mobile.view.closed";
    private const string ViewReadyTopic = "mobile.view.ready";

    private IPluginContext _context = null!;
    private CompanionProcess _viewer = null!;
    private readonly ConcurrentDictionary<string, MirrorSession> _sessions = new();
    private readonly ConcurrentDictionary<string, byte> _starting = new();
    private string _status = string.Empty;
    private volatile List<PhoneInfo> _phones = [];

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _viewer = new CompanionProcess(Path.Combine(context.Paths.InstallDir, "companion", "QuantumHub.MobileMirror.exe"), context);

        context.Bus.Handle("screen.open", async (request, t) => HubPayload.Json(await OpenAsync(Target(request), t)));
        context.Bus.Handle("screen.close", async (request, _) =>
        {
            await CloseAsync(Target(request), tellPhone: true);
            return HubPayload.Empty;
        });
        context.Bus.Handle("screen.sessions", (_, _) => ValueTask.FromResult(HubPayload.Json(_sessions.Values.ToList())));

        HandleTray(context.Bus);

        // Окно общее для всех аппов qh.mobile: оно закрылось — показ больше не нужен.
        // Кнопка «Подключить» в окне или трее: показ остановлен, окно осталось.
        context.Bus.Handle("view.open", async (request, t) =>
        {
            if (request.Payload.AsJson<JsonElement>().TryGetProperty("key", out var key) && key.GetString() is { } device)
                await OpenAsync(device, t);
            return HubPayload.Empty;
        });

        // Кнопка на телефоне: «Показать экран на ПК».
        await context.Bus.SubscribeAsync("mobile.event", e =>
        {
            var phoneEvent = e.Payload.AsJson<JsonElement>();
            if (phoneEvent.GetProperty("topic").GetString() != "app.request") return;
            if (!phoneEvent.TryGetProperty("body", out var body) || body.ValueKind != JsonValueKind.Object) return;
            if (!body.TryGetProperty("feature", out var feature) || feature.GetString() != "screen") return;
            var device = phoneEvent.GetProperty("device").GetString() ?? string.Empty;
            _ = Task.Run(async () =>
            {
                try { await OpenAsync(device, CancellationToken.None); }
                catch (HubCallException ex) { context.Logger.Warning(ex.Message); }
            });
        }, token);

        context.Bus.Handle("view.close", async (request, _) =>
        {
            if (request.Payload.AsJson<JsonElement>().TryGetProperty("key", out var key) && key.GetString() is { } device)
                await CloseAsync(device, tellPhone: true);
            return HubPayload.Empty;
        });
        await context.Bus.SubscribeAsync(ViewReadyTopic, e =>
        {
            foreach (var session in _sessions.Values) _ = context.Bus.PublishAsync(ViewOpenedTopic, HubPayload.Json(View(session)));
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

    /// <summary>Список для страницы. GetPages ждать шину не должен, поэтому список живёт здесь и обновляется по событиям.</summary>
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

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        foreach (var device in _sessions.Keys) await CloseAsync(device, tellPhone: true);
        _viewer.Dispose();
    }

    private static string Target(HubRequest request) =>
        request.Payload.AsJson<MirrorTarget>()?.Device is { Length: > 0 } device
            ? device
            : throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Нужен id телефона.", "A phone id is required."));

    /// <summary>Просит телефон показать экран. Телефон спросит пользователя, поэтому ждём долго.</summary>
    private async Task<MirrorSession> OpenAsync(string device, CancellationToken token)
    {
        if (_sessions.TryGetValue(device, out var running))
        {
            _viewer.Ensure();
            return running;
        }
        if (!_starting.TryAdd(device, 0))
            throw new HubCallException(StatusCode.FailedPrecondition, Loc.T("Телефон уже спрашивает разрешение.", "The phone is already asking for permission."));

        try
        {
            SetStatus(Loc.T("Жду разрешения на телефоне…", "Waiting for permission on the phone…"));
            var phones = (await _context.Bus.CallAsync(Link, "mobile.devices", token: token)).AsJson<List<PhoneInfo>>() ?? [];
            var phone = phones.FirstOrDefault(p => p.Id == device)
                        ?? throw new HubCallException(StatusCode.NotFound, Loc.T("Нет такого телефона.", "No such phone."));

            var config = _context.Config;
            var reply = await _context.Bus.CallAsync(Link, "mobile.call", HubPayload.Json(new
            {
                device,
                method = "screen.start",
                body = new
                {
                    maxSize = (int)config.Get("maxSize", 1280d),
                    fps = (int)config.Get("fps", 30d),
                    quality = (int)config.Get("quality", 70d),
                    audio = config.Get("audio", true),
                },
                timeoutSeconds = 100,
            }), TimeSpan.FromSeconds(110), token);

            var started = reply.AsJson<JsonElement>();
            var stream = started.GetProperty("stream").GetUInt32();
            var session = new MirrorSession(device, phone.Name, stream, $"mobile.stream.{device}.{stream}",
                started.GetProperty("width").GetInt32(), started.GetProperty("height").GetInt32(),
                started.TryGetProperty("contentType", out var type) ? type.GetString() ?? "image/jpeg" : "image/jpeg",
                started.TryGetProperty("audioStream", out var audio) && audio.GetUInt32() is > 0 and var audioStream ? $"mobile.stream.{device}.{audioStream}" : null,
                started.TryGetProperty("audioFormat", out var audioFormat) ? audioFormat.GetString() : null);

            _sessions[device] = session;
            _viewer.Ensure();
            await _context.Bus.PublishAsync(OpenedTopic, HubPayload.Json(session), token);
            await _context.Bus.PublishAsync(ViewOpenedTopic, HubPayload.Json(View(session)), token);
            SetStatus(Loc.T($"Показываю экран {phone.Name}", $"Showing the screen of {phone.Name}"));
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

    /// <summary>Описание для общего окна аппов qh.mobile.</summary>
    private object View(MirrorSession session) => new
    {
        owner = _context.Manifest.Id,
        key = session.Device,
        title = Loc.T($"Экран: {session.DeviceName}", $"Screen: {session.DeviceName}"),
        topic = session.Topic,
        width = session.Width,
        height = session.Height,
        audioTopic = session.AudioTopic,
        audioFormat = session.AudioFormat,
        kind = "screen",
    };

    private async Task CloseAsync(string device, bool tellPhone)
    {
        if (!_sessions.TryRemove(device, out _)) return;
        await _context.Bus.PublishAsync(ClosedTopic, HubPayload.Json(new MirrorTarget(device)));
        await _context.Bus.PublishAsync(ViewClosedTopic, HubPayload.Json(new { owner = _context.Manifest.Id, key = device }));
        SetStatus(Loc.T("Показ остановлен", "Sharing stopped"));
        if (!tellPhone) return;
        try
        {
            await _context.Bus.CallAsync(Link, "mobile.call", HubPayload.Json(new { device, method = "screen.stop" }), TimeSpan.FromSeconds(5));
        }
        catch (HubCallException)
        {
            // Телефон ушёл из сети: показ у него остановится сам.
        }
    }

    private void SetStatus(string status)
    {
        _status = status;
        _context.Ui.Set("status", status);
    }

    // #<UNRV>
    /// <summary>Телефоны в меню трея. Id строк те же, что у кнопок страницы.</summary>
    private void HandleTray(IHubBus bus)
    {
        bus.Handle(TrayMethods.Items, (_, _) => ValueTask.FromResult(HubPayload.Json(_phones
            .Where(phone => _sessions.ContainsKey(phone.Id) || phone.Online && phone.Features.Contains("screen"))
            .Select(phone => _sessions.ContainsKey(phone.Id)
                ? new { id = $"close:{phone.Id}", title = Loc.T($"Остановить: {phone.Name}", $"Stop: {phone.Name}") }
                : new { id = $"open:{phone.Id}", title = Loc.T($"Показать экран: {phone.Name}", $"Show screen: {phone.Name}") }))));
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
        var cards = phones.Select(p => Ui.Card(
            $"{(p.Online ? "●" : "○")} {p.Name}",
            p.Online ? p.Features.Contains("screen") ? p.Model : Loc.T("Приложение на телефоне не умеет показывать экран", "The phone app cannot share the screen") : Loc.T("Не в сети", "Offline"),
            _sessions.ContainsKey(p.Id)
                ? Ui.Button($"close:{p.Id}", Loc.T("Остановить", "Stop"))
                : Ui.Button($"open:{p.Id}", Loc.T("Показать экран", "Show screen"), accent: true))).ToArray();

        _context.Ui.Set("status", _status);
        yield return Ui.Page("main", Loc.T("Экран телефона", "Phone screen"), "E8EA",
            Ui.BoundText("status", "caption"),
            cards.Length == 0
                ? Ui.Info(Loc.T("Нет телефонов", "No phones"), Loc.T("Сначала сопряги телефон в плагине Mobile.", "Pair a phone in the Mobile plugin first."))
                : Ui.Stack(cards),
            Ui.Text(Loc.T("Телефон спросит разрешение на запись экрана: так требует Android. Если приложение не на экране, придёт уведомление.",
                "The phone asks for permission to record the screen, as Android requires. If the app is not open, a notification appears."), "caption"));
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        if (uiEvent.NodeId.StartsWith("open:", StringComparison.Ordinal))
        {
            var device = uiEvent.NodeId["open:".Length..];
            _ = Task.Run(async () =>
            {
                try { await OpenAsync(device, CancellationToken.None); }
                catch (HubCallException) { }
            });
        }
        else if (uiEvent.NodeId.StartsWith("close:", StringComparison.Ordinal))
        {
            _ = CloseAsync(uiEvent.NodeId["close:".Length..], tellPhone: true);
        }
    }
}
