// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Waiter;

/// <summary>
/// Окошко «я отошёл». Плагин хранит текст и время, а рисует их компаньон, который запущен, только пока есть что показывать.
/// </summary>
[HubPlugin]
public sealed class WaiterPlugin : IHubPlugin, IUiProvider
{
    /// <summary>Топик изменений. Тело: <see cref="WaiterSnapshot"/> в JSON.</summary>
    public const string ChangedTopic = "waiter.changed";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly WaiterState _state = new();
    private IPluginContext _context = null!;
    private CompanionProcess _companion = null!;
    private WaiterStream _stream = null!;
    private int _pid;

    /// <inheritdoc/>
    public Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _companion = new CompanionProcess(Path.Combine(context.Paths.InstallDir, "companion", "QuantumHub.Waiter.exe"), context);
        _stream = new WaiterStream((method, body) => context.Bus.CallAsync("cap:discord.remote", method, body, TimeSpan.FromSeconds(15)).AsTask(), context.Logger.Info);
        context.Config.Changed += OnConfigChanged;

        context.Bus.Handle("waiter.show", async (request, _) =>
        {
            var text = request.Payload.AsText();
            // Окно могли снять диспетчером задач: тогда это новое окно, а не смена текста.
            await ChangeAsync(state =>
            {
                if (!_companion.IsRunning) state.Hide();
                if (!state.Show(text, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())) state.Ask();
            });
            return HubPayload.Empty;
        });
        Handle("waiter.ask", state => state.Ask());
        Handle("waiter.cancel", state => state.Cancel());
        context.Bus.Handle("waiter.hide", async (_, _) =>
        {
            await HideAsync();
            return HubPayload.Empty;
        });
        context.Bus.Handle("waiter.opened", (request, _) =>
        {
            _pid = request.Payload.AsJson<int>();
            FollowDiscord();
            return ValueTask.FromResult(HubPayload.Empty);
        });
        context.Bus.Handle("waiter.get", async (_, _) =>
        {
            await _gate.WaitAsync(CancellationToken.None);
            try { return HubPayload.Json(_state.Snapshot(Options())); }
            finally { _gate.Release(); }
        });
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken token)
    {
        _context.Config.Changed -= OnConfigChanged;
        _stream.Forget();
        _companion.Dispose();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        yield return Ui.Page("main", "Waiter", "E8BD",
            Ui.Row(
                Ui.Button("ask", Loc.T("Написать текст…", "Write a text…"), accent: true),
                Ui.Button("hide", Loc.T("Закрыть окно", "Close the window"))),
            Ui.Card(Loc.T("Картинка", "Picture"), Loc.T("Фон окна.", "The background of the window."),
                Ui.Row(
                    Ui.FilePicker("picture.pick", Loc.T("Выбрать…", "Choose…"), ".jpg", ".jpeg", ".png", ".bmp", ".gif"),
                    Ui.Button("picture.reset", Loc.T("Встроенная", "Built-in")))));
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        switch (uiEvent.NodeId, uiEvent.Event)
        {
            case ("ask", "click"): _ = ChangeAsync(state => state.Ask()); break;
            case ("hide", "click"): _ = HideAsync(); break;
            case ("picture.pick", "changed"): SetPicture(uiEvent.Value); break;
            case ("picture.reset", "click"): SetPicture(string.Empty); break;
        }
    }

    private void Handle(string method, Action<WaiterState> change) => _context.Bus.Handle(method, async (_, _) =>
    {
        await ChangeAsync(change);
        return HubPayload.Empty;
    });

    private void SetPicture(string path)
    {
        _context.Config.Set("picture", path);
        _ = ChangeAsync(_ => { });
    }

    private void OnConfigChanged(string key)
    {
        if (key is "discordSwitch" or "discordStart") FollowDiscord();
        else _ = ChangeAsync(_ => { });
    }

    /// <summary>Показывает открытое окно в Discord, если это включено.</summary>
    private void FollowDiscord()
    {
        if (_pid != 0) _stream.Enter(_pid, _context.Config.Get("discordSwitch", false), _context.Config.Get("discordStart", false));
    }

    /// <summary>Сначала возвращает демку, потом закрывает окно: без окна Discord сам выключил бы её.</summary>
    private async Task HideAsync()
    {
        _pid = 0;
        await _stream.LeaveAsync();
        await ChangeAsync(state => state.Hide());
    }

    /// <summary>Меняет состояние, приводит компаньон в соответствие и рассылает снимок. Всё по очереди, чтобы снимки не перепутались.</summary>
    private async Task ChangeAsync(Action<WaiterState> change)
    {
        await _gate.WaitAsync();
        try
        {
            change(_state);
            if (_state.NeedsWindow) _companion.Ensure();
            else _companion.Stop();
            await _context.Bus.PublishAsync(ChangedTopic, HubPayload.Json(_state.Snapshot(Options())));
        }
        catch (Exception ex) when (ex is HubCallException or IOException or ObjectDisposedException or System.ComponentModel.Win32Exception)
        {
            _context.Logger.Warning(Loc.T($"Не удалось обновить окно: {ex.Message}", $"Could not update the window: {ex.Message}"));
        }
        finally
        {
            _gate.Release();
        }
    }

    private WaiterWindowOptions Options() => new(
        _context.Config.Get("showClock", true),
        _context.Config.Get("showElapsed", true),
        _context.Config.Get("showText", true),
        _context.Config.Get("showHistory", true),
        _context.Config.Get("topmost", false),
        (_context.Config.Get("picture", string.Empty) ?? string.Empty).Trim().Trim('"'));
}
