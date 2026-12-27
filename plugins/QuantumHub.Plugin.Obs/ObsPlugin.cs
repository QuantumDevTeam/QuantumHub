// #<UNRV>
using System.Net;
using System.Text.Json;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Obs;

/// <summary>
/// Помощник для OBS. Следит, запущен ли он: по этому сигналу другие плагины прячут от записи свои окна. И отдаёт страницы виджетов, которые
/// добавляются в сцену источником «Браузер». Трек берёт у <c>media.player</c>, уведомления — у Notifications.
/// </summary>
[HubPlugin]
public sealed class ObsPlugin : IHubPlugin, IDependencyAware, IUiProvider
{
    /// <summary>Отвечает, запущена ли программа записи. Имя то же, что у <see cref="CaptureGuard.StateMethod"/>.</summary>
    public const string StateMethod = "obs.state";

    /// <summary>Топик её запуска и закрытия. Тело: <see cref="ObsState"/> в JSON.</summary>
    public const string ChangedTopic = "obs.changed";

    private const string Activity = "cap:user.activity";
    private const string Player = "cap:media.player";
    private static readonly TimeSpan ShortCall = TimeSpan.FromSeconds(2);

    private readonly List<IDisposable> _subscriptions = [];
    private readonly NoticeFeed _notices = new(TimeProvider.System);
    // Порт в настройках меняют цифра за цифрой: перезапуски сервера идут по одному.
    private readonly SemaphoreSlim _serverGate = new(1, 1);
    private IPluginContext _context = null!;
    private WidgetServer? _server;
    private int _port;
    private volatile bool _running;
    private bool _stopped;

    /// <summary>Ответ process.list.</summary>
    private sealed record ProcessList(string[] Names);

    /// <summary>Тело notify.hide и notify.action.</summary>
    private sealed record NoticeKey(string? Key);

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        context.Bus.Handle(StateMethod, (_, _) => ValueTask.FromResult(HubPayload.Json(new ObsState(_running))));
        context.Bus.Handle("obs.widgets", (_, _) => ValueTask.FromResult(HubPayload.Json(new { track = Link("track"), notices = Link("notices") })));

        _subscriptions.Add(await context.Bus.SubscribeAsync("activity.process.changed", _ => Run(ReadProcessesAsync), token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("notify.display", e => _notices.Add(e.Payload.AsJson<PcNotification>()), token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("notify.image", e => _notices.SetImage(e.Payload.AsJson<PcImage>()), token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("notify.hide", e => _notices.Hide(e.Payload.AsJson<NoticeKey>()?.Key), token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("notify.action", e => _notices.Hide(e.Payload.AsJson<NoticeKey>()?.Key), token));
        context.Config.Changed += OnConfigChanged;

        ShowState();
        await RestartServerAsync();
        await WatchAsync();
        // Плагины, запущенные раньше, уже спросили и ответа не получили.
        await PublishAsync();
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        _context.Config.Changed -= OnConfigChanged;
        foreach (var subscription in _subscriptions) subscription.Dispose();

        await _serverGate.WaitAsync(token);
        _stopped = true;
        if (_server is not null) await _server.DisposeAsync();
        _serverGate.Release();
    }

    /// <inheritdoc/>
    public Task OnDependencyRestartedAsync(string providerId, CancellationToken token) => WatchAsync();

    /// <summary>Просит следить за программами записи. Список хранит плагин активности, и его новый экземпляр о нём не знает.</summary>
    private async Task WatchAsync()
    {
        await _context.Bus.CallAsync(Activity, "process.watch", Programs());
        await ReadProcessesAsync();
    }

    private async Task ReadProcessesAsync()
    {
        var running = (await _context.Bus.CallAsync(Activity, "process.list", Programs())).AsJson<ProcessList>()?.Names.Length > 0;
        if (running == _running) return;

        _running = running;
        ShowState();
        await PublishAsync();
    }

    private async Task PublishAsync() => await _context.Bus.PublishAsync(ChangedTopic, HubPayload.Json(new ObsState(_running)));

    private HubPayload Programs() => HubPayload.Json(new { names = _context.Config.Get<List<string>>("programs") ?? ["obs64"] });

    private void ShowState() => _context.Ui.SetStatus("obs", _running ? UiLevel.Ok : UiLevel.Off,
        _running ? Loc.T("OBS запущен", "OBS is running") : Loc.T("OBS не запущен", "OBS is not running"),
        _running ? Loc.T("окна с режимом «Пока запущен OBS» спрятаны от записи", "windows set to “While OBS is running” are hidden from recording")
            : Loc.T("окна хаба видны как обычно", "hub windows are visible as usual"));

    private void OnConfigChanged(string key)
    {
        if (key == "port") Run(RestartServerAsync);
        if (key == "programs") Run(WatchAsync);
    }

    private async Task RestartServerAsync()
    {
        await _serverGate.WaitAsync();
        try
        {
            var port = _context.Config.Get("port", 47830);
            if (_stopped || port == _port) return;
            if (_server is not null) await _server.DisposeAsync();
            _server = null;
            _port = 0;

            var server = new WidgetServer(ReplyAsync, _context.Logger.Warning);
            try
            {
                server.Start(port);
                _server = server;
                _port = port;
                _context.Ui.SetStatus("server", UiLevel.Ok, Loc.T("Виджеты работают", "Widgets are working"), $"localhost:{port}");
            }
            catch (Exception ex) when (ex is HttpListenerException or ArgumentException)
            {
                _context.Logger.Warning(ex.Message);
                _context.Ui.SetStatus("server", UiLevel.Error, Loc.T("Виджеты не работают", "Widgets are not working"),
                    Loc.T($"порт {port} занят, выбери другой в настройках", $"port {port} is busy, choose another one in the settings"));
            }

            foreach (var widget in new[] { "track", "notices" })
            {
                _context.Ui.Set($"{widget}.link", Link(widget));
                _context.Ui.Set($"{widget}.preview", _port == 0 ? string.Empty : Link(widget) + "?preview=1");
            }
        }
        finally
        {
            _serverGate.Release();
        }
    }

    private string Link(string widget) => _port == 0 ? string.Empty : $"http://localhost:{_port}/{widget}";

    /// <summary>Отвечает странице виджета.</summary>
    private async Task<WidgetReply?> ReplyAsync(string path, string? id) => path switch
    {
        "/track" => Resource("track.html", "text/html; charset=utf-8"),
        "/notices" => Resource("notices.html", "text/html; charset=utf-8"),
        "/widget.css" => Resource("widget.css", "text/css; charset=utf-8"),
        "/widget.js" => Resource("widget.js", "text/javascript; charset=utf-8"),
        "/track.json" => Json(new { look = Look(), track = View(await CurrentAsync()) }),
        "/cover" => await CoverAsync(id),
        "/notices.json" => Json(new { look = Look(), notices = Notices().Select(notice => new { notice.Id, notice.Title, notice.Subtitle, image = notice.Image is null ? 0 : notice.ImageVersion, pending = notice.ImagePending }) }),
        "/notice-image" => Image(Notices().FirstOrDefault(notice => notice.Id.ToString() == id)?.Image),
        _ => null,
    };

    private object Look()
    {
        var config = _context.Config;
        return new
        {
            show = config.Get("trackShow", "change"),
            seconds = config.Get("trackSeconds", 10d),
            progress = config.Get("trackProgress", true),
            side = config.Get("side", "right"),
            colors = config.Get("colors", "picture"),
            opacity = Math.Clamp(config.Get("opacity", 92d), 20, 100) / 100,
        };
    }

    private static object? View(Track? track) => track is null ? null
        : new { track.Title, track.Artist, track.Playing, position = track.PositionSec, duration = track.DurationSec, track.Cover };

    private IReadOnlyList<WidgetNotice> Notices() => _context.Config.Get("notices", false) ? _notices.Current() : [];

    private async Task<Track?> CurrentAsync()
    {
        try
        {
            return (await _context.Bus.CallAsync(Player, "player.current", timeout: ShortCall)).AsJson<Track>();
        }
        catch (Exception ex) when (ex is HubCallException or TimeoutException)
        {
            return null; // Плагина Music нет или он перезапускается.
        }
    }

    private async Task<WidgetReply?> CoverAsync(string? id)
    {
        // Трек мог смениться, пока страница просила обложку: чужую под этим именем отдавать нельзя.
        if ((await CurrentAsync())?.Cover is not { } cover || cover != id) return null;
        return Image((await _context.Bus.CallAsync(Player, "player.thumbnail", timeout: ShortCall)).Data.ToArray());
    }

    private static WidgetReply? Image(byte[]? image) =>
        image is not { Length: > 2 } ? null : new WidgetReply(image, image[0] == 0xFF && image[1] == 0xD8 ? "image/jpeg" : "image/png");

    private static WidgetReply Json(object value) => new(JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web), "application/json; charset=utf-8");

    private static WidgetReply Resource(string name, string type)
    {
        using var stream = typeof(ObsPlugin).Assembly.GetManifestResourceStream(name)!;
        var body = new byte[stream.Length];
        stream.ReadExactly(body);
        return new WidgetReply(body, type);
    }

    /// <summary>Работа в фоне по событию: отказ другого плагина уходит в журнал.</summary>
    private void Run(Func<Task> action) => _ = Task.Run(async () =>
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is HubCallException or TimeoutException)
        {
            _context.Logger.Warning(ex.Message);
        }
    });

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        yield return Ui.Page("main", Loc.T("Виджеты", "Widgets"), "E7C8",
            Ui.Status("obs"),
            Ui.Status("server"),
            Ui.Text(Loc.T("В OBS: Источники → + → Браузер. Вставь ссылку и поставь размер 520 × 170 для трека или 520 × 600 для уведомлений.",
                "In OBS: Sources → + → Browser. Paste the link and set the size to 520 × 170 for the track or 520 × 600 for notifications.")),
            Ui.Card(Loc.T("Трек", "Track"), Loc.T("Обложка, название и время. Так это выглядит в сцене.", "The cover, title and time. This is how it looks in the scene."),
                Ui.Stack(Ui.Web("track.preview", 150), Ui.Copy("track.link"))),
            Ui.Card(Loc.T("Уведомления", "Notifications"), Loc.T("Уведомления плагинов в кадре. Виджет работает, только пока включён.", "Notifications of plugins in the scene. The widget works only while it is on."),
                Ui.Stack(Ui.Toggle("notices").Bind("value", "config:notices"), Ui.Web("notices.preview", 130), Ui.Copy("notices.link"))));
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        // Переключатель меняет настройку сам, других действий на странице нет.
    }

    /// <summary>Строки состояния собраны на прежнем языке.</summary>
    public void OnLanguageChanged() => ShowState();
}
