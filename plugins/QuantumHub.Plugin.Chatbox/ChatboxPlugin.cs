using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Chatbox;

/// <summary>Состояние плагина. Ответ chatbox.state и тело события chatbox.changed.</summary>
/// <param name="GameRunning">Запущен ли VRChat.</param>
/// <param name="Sending">Включена ли отправка.</param>
/// <param name="Status">Личный статус.</param>
/// <param name="Statuses">Сохранённые статусы, новые первыми.</param>
/// <param name="Preview">Что сейчас показывается в чатбоксе.</param>
/// <param name="OnTop">Держать ли мини-окно поверх остальных.</param>
/// <param name="HideFromCapture">Прятать ли мини-окно от записи экрана прямо сейчас.</param>
public sealed record ChatboxState(bool GameRunning, bool Sending, string Status, IReadOnlyList<string> Statuses, string Preview, bool OnTop,
    bool HideFromCapture = false);

/// <summary>
/// Чатбокс VRChat. Сам плагин знает только про личный статус и время, остальное берёт у других: окно, VR и запуск
/// игры у user.activity, музыку у media.player, загрузку у system.stats, а отправляет через vrchat.osc.
/// </summary>
[HubPlugin]
public sealed class ChatboxPlugin : IHubPlugin, IDependencyAware, IUiProvider
{
    /// <summary>Топик изменения состояния. Его слушает мини-окно.</summary>
    public const string ChangedTopic = "chatbox.changed";

    private const string GameProcess = "VRChat";
    private const int MaxStatuses = 30;

    private sealed record Names(string[] Value);

    private sealed record ProcessChange(string Name, bool Running);

    private IPluginContext _context = null!;
    private ChatboxEngine _engine = null!;
    private CompanionProcess _panel = null!;
    private IDisposable? _subscription;
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private string _published = string.Empty;
    private CaptureGuard _capture = null!;

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _engine = new ChatboxEngine(new BusChatData(context.Bus, ShowAway), new OscChatSink(context.Bus), ReadOptions);
        _panel = new CompanionProcess(Path.Combine(context.Paths.InstallDir, "companion", "QuantumHub.VrChatPanel.exe"), context);
        _capture = new CaptureGuard(context, Publish);

        context.Bus.Handle("chatbox.state", (_, _) => ValueTask.FromResult(HubPayload.Json(State())));
        context.Bus.Handle("chatbox.status.set", (request, _) =>
        {
            SetStatus(request.Payload.AsText());
            return ValueTask.FromResult(HubPayload.Empty);
        });
        context.Bus.Handle("chatbox.status.remove", (request, _) =>
        {
            var text = request.Payload.AsText();
            context.Config.Set("statuses", Statuses().Where(status => status != text).ToList());
            Publish();
            return ValueTask.FromResult(HubPayload.Empty);
        });
        context.Bus.Handle("chatbox.chat.send", async (request, _) =>
        {
            if (!await _engine.SendMessageAsync(request.Payload.AsText(), DateTimeOffset.Now))
                throw new HubCallException(StatusCode.FailedPrecondition, Loc.T("Сообщение не отправлено: VRChat не запущен или отправка выключена.", "Message not sent: VRChat is not running or sending is off."));
            return HubPayload.Empty;
        });
        context.Bus.Handle("chatbox.sending.set", (request, _) =>
        {
            context.Config.Set("sending", request.Payload.AsText() == "true");
            Publish();
            return ValueTask.FromResult(HubPayload.Empty);
        });

        context.Bus.Handle("chatbox.ontop.set", (request, _) =>
        {
            // Окно узнает о смене через OnConfigChanged.
            context.Config.Set("panelOnTop", request.Payload.AsText() == "true");
            return ValueTask.FromResult(HubPayload.Empty);
        });

        context.Config.Changed += OnConfigChanged;

        _subscription = await context.Bus.SubscribeAsync("activity.process.changed", OnProcessChanged, token);
        await _capture.StartAsync(token);
        await WatchGameAsync(token);

        _stop = new CancellationTokenSource();
        _loop = Task.Run(() => RunAsync(_stop.Token), CancellationToken.None);
    }

    /// <summary>Просит следить за игрой. Список хранит плагин активности, и его новый экземпляр о нём не знает.</summary>
    private async Task WatchGameAsync(CancellationToken token)
    {
        var names = HubPayload.Json(new { names = new[] { GameProcess } });
        await _context.Bus.CallAsync("cap:user.activity", "process.watch", names, token: token);
        var running = (await _context.Bus.CallAsync("cap:user.activity", "process.list", names, token: token)).AsJson<ProcessList>();
        SetGameRunning(running?.Names.Length > 0);
    }

    /// <inheritdoc/>
    public Task OnDependencyRestartedAsync(string providerId, CancellationToken token) =>
        providerId == _context.Manifest.Id ? Task.CompletedTask : WatchGameAsync(token);

    private sealed record ProcessList(string[] Names);

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        _capture.Dispose();
        _subscription?.Dispose();
        if (_stop is not null) await _stop.CancelAsync();
        if (_loop is not null) await _loop;
        _panel.Dispose();
    }

    private void OnProcessChanged(HubEvent hubEvent)
    {
        if (hubEvent.Payload.AsJson<ProcessChange>() is { Name: GameProcess } change) SetGameRunning(change.Running);
    }

    private void SetGameRunning(bool running)
    {
        _engine.GameRunning = running;
        ShowGame();
        if (running && _context.Config.Get("openPanel", true)) _panel.Ensure();
        if (!running) _panel.Stop();
        Publish();
    }

    // #<UNRV>
    /// <summary>Строка состояния: игра и отправка.</summary>
    private void ShowGame()
    {
        var sending = _context.Config.Get("sending", true);
        _context.Ui.SetStatus("game",
            !_engine.GameRunning ? UiLevel.Off : sending ? UiLevel.Ok : UiLevel.Warning,
            _engine.GameRunning ? Loc.T("VRChat запущен", "VRChat is running") : Loc.T("VRChat не запущен", "VRChat is not running"),
            sending ? Loc.T("отправка включена", "sending is on") : Loc.T("отправка выключена", "sending is off"));
    }

    /// <inheritdoc/>
    public void OnLanguageChanged() => ShowGame();

    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await _engine.TickAsync();
                    _context.Ui.Set("preview", _engine.Preview);
                    if (_engine.Preview != _published) Publish();
                }
                catch (HubCallException ex)
                {
                    _context.Logger.Warning(ex.Message);
                }

                await Task.Delay(TimeSpan.FromSeconds(Math.Max(_context.Config.Get("intervalSeconds", 3d), 2)), token);
            }
        }
        catch (OperationCanceledException)
        {
            // Плагин останавливается.
        }
    }

    // #<UNRV>
    private bool ShowAway() => _context.Config.Get("showAway", true);

    private ChatboxOptions ReadOptions()
    {
        var config = _context.Config;
        return new ChatboxOptions(
            config.Get("sending", true),
            config.Get("status", string.Empty)!,
            new ChatModules(
                config.Get("modStatus", true),
                config.Get("modWindow", true),
                config.Get("modComponent", false),
                config.Get("modTime", true),
                config.Get("modMedia", true)),
            TimeSpan.FromSeconds(config.Get("chatHoldSeconds", 8d)),
            new ChatFormat(
                config.Get("vrText", "In VR")!,
                config.Get("timeFormat", "HH:mm")!,
                config.Get("showProgress", true),
                config.Get("showCpu", true),
                config.Get("showGpu", true),
                config.Get("showRam", true),
                config.Get("showVram", true),
                config.Get("windowSource", "process")!,
                config.Get("template", new List<string>()),
                config.Get("awayText", "Away")!));
    }

    private void OnConfigChanged(string key)
    {
        if (key == "sending") ShowGame();
        if (key is "status" or "sending" or "panelOnTop" or "panelCapture") Publish();
    }

    private List<string> Statuses() => _context.Config.Get("statuses", new List<string>())!;

    private void SetStatus(string text)
    {
        var status = text.Trim();
        _context.Config.Set("status", status);
        if (status.Length > 0)
        {
            var statuses = Statuses();
            statuses.Remove(status);
            statuses.Insert(0, status);
            if (statuses.Count > MaxStatuses) statuses.RemoveRange(MaxStatuses, statuses.Count - MaxStatuses);
            _context.Config.Set("statuses", statuses);
        }

        Publish();
    }

    private ChatboxState State() => new(_engine.GameRunning, _context.Config.Get("sending", true),
        _context.Config.Get("status", string.Empty)!, Statuses(), _engine.Preview, _context.Config.Get("panelOnTop", true),
        _capture.Hides(_context.Config.Get("panelCapture", CaptureGuard.WithObs)));

    private void Publish()
    {
        _published = _engine.Preview;
        _ = _context.Bus.PublishAsync(ChangedTopic, HubPayload.Json(State()));
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        yield return Ui.Page("main", Loc.T("Чатбокс", "Chatbox"), "E8BD",
            Ui.Status("game", Ui.Button("panel", Loc.T("Открыть мини-окно", "Open the mini window"))),
            Ui.Bubble("preview", Loc.T("Ты", "You"), Loc.T("Пока пусто", "Nothing yet")),
            Ui.Card(Loc.T("Личный статус", "Personal status"), Loc.T("Enter сохраняет.", "Enter saves."), Ui.TextBox("status", Loc.T("Что у тебя сейчас?", "What's up?")).Bind("value", "config:status")),
            Ui.Card(Loc.T("Сообщение", "Message"), Loc.T("Enter отправляет.", "Enter sends."), Ui.TextBox("chat", Loc.T("Написать в чат", "Write to chat"))));
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        switch (uiEvent.NodeId)
        {
            case "panel":
                _panel.Ensure();
                break;
            case "chat" when uiEvent.Event == "submit":
                _ = _engine.SendMessageAsync(uiEvent.Value, DateTimeOffset.Now);
                break;
        }
    }

    /// <summary>Данные из других плагинов. Если кого-то нет, его строка просто не показывается.</summary>
    private sealed class BusChatData(IHubBus bus, Func<bool> showAway) : IChatData
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

        private sealed record Window(string Process, string Title);

        private sealed record VrState(bool Active);

        private sealed record IdleState(bool IsIdle);

        public async Task<ChatInputs> ReadAsync(string status, ChatModules modules)
        {
            var window = modules.Window ? await TryAsync<Window>("cap:user.activity", "window.current") : null;
            var vr = modules.Window ? await TryAsync<VrState>("cap:user.activity", "vr.get") : null;
            var idle = modules.Status && showAway() ? await TryAsync<IdleState>("cap:user.activity", "idle.get") : null;
            var stats = modules.Component ? await TryAsync<StatsInfo>("cap:system.stats", "stats.get") : null;
            var media = modules.Media ? await TryAsync<MediaInfo>("cap:media.player", "player.current") : null;

            return new ChatInputs(status, window?.Process, vr?.Active == true, stats, media, DateTimeOffset.Now, window?.Title, idle?.IsIdle == true);
        }

        private async Task<T?> TryAsync<T>(string target, string method) where T : class
        {
            try
            {
                return (await bus.CallAsync(target, method, timeout: Timeout)).AsJson<T>();
            }
            catch (HubCallException)
            {
                return null;
            }
        }
    }

    /// <summary>Отправка через возможность vrchat.osc.</summary>
    private sealed class OscChatSink(IHubBus bus) : IChatSink
    {
        public async Task SendAsync(string text, bool notify) =>
            await bus.CallAsync("cap:vrchat.osc", "chatbox.send", HubPayload.Json(new { text, notify }));
    }
}
