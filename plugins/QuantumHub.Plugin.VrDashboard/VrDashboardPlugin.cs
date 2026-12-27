using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.VrDashboard;

/// <summary>Состояние из возможности user.activity.</summary>
/// <param name="Active">Запущен ли VR.</param>
public sealed record VrState(bool Active);

// #<UNRV>
/// <summary>То, что нужно странице из состояния плагина Discord Remote.</summary>
/// <param name="Connected">Есть ли связь с Discord.</param>
/// <param name="Authorized">Дал ли пользователь доступ.</param>
/// <param name="Status">Что происходит, словами.</param>
public sealed record DiscordLink(bool Connected, bool Authorized, string? Status);

/// <summary>
/// Запускает панель SteamVR, пока работает VR. Сама панель — внешний процесс: библиотека OpenVR не должна жить в
/// хабе, и её сбой не должен его ронять. Здесь только запуск, настройки и страница состояния.
/// </summary>
[HubPlugin]
public sealed class VrDashboardPlugin : IHubPlugin, IDependencyAware, IUiProvider
{
    /// <summary>Как часто проверять, что панель жива.</summary>
    private static readonly TimeSpan WatchEvery = TimeSpan.FromSeconds(15);

    private IPluginContext _context = null!;
    private CompanionProcess _panel = null!;
    private readonly List<IDisposable> _subscriptions = [];
    private CancellationTokenSource? _stop;
    private Task? _watch;
    private volatile bool _vrActive;
    /// <summary>Открыта ли панель в шлеме. Сообщает сама панель.</summary>
    private volatile bool _visible;
    /// <summary>Discord или null, если плагина Discord Remote нет.</summary>
    private volatile DiscordLink? _discord;

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _panel = new CompanionProcess(Path.Combine(context.Paths.InstallDir, "companion", "QuantumHub.VrDashboard.exe"), context);

        _subscriptions.Add(await context.Bus.SubscribeAsync("activity.vr.changed", e => OnVr(e.Payload.AsJson<VrState>()), token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("vr.dashboard.visible", e =>
        {
            _visible = e.Payload.AsText() == "true";
            PushState();
        }, token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("discord.remote.changed", e =>
        {
            _discord = e.Payload.AsJson<DiscordLink>();
            PushState();
        }, token));
        OnVr((await context.Bus.CallAsync("cap:user.activity", "vr.get", token: token)).AsJson<VrState>());

        _stop = new CancellationTokenSource();
        _watch = Task.Run(() => WatchAsync(_stop.Token), CancellationToken.None);
    }

    /// <inheritdoc/>
    public async Task OnDependencyRestartedAsync(string providerId, CancellationToken token) =>
        OnVr((await _context.Bus.CallAsync("cap:user.activity", "vr.get", token: token)).AsJson<VrState>());

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        if (_stop is not null) await _stop.CancelAsync();
        if (_watch is not null) await _watch;
        _panel.Dispose();
    }

    /// <summary>VR запустился или закрылся.</summary>
    private void OnVr(VrState? state)
    {
        _vrActive = state?.Active == true;
        if (_vrActive) _panel.Ensure();
        else
        {
            _panel.Stop();
            _visible = false;
        }

        PushState();
    }

    /// <summary>Возвращает панель, если она упала, пока VR работает.</summary>
    private async Task WatchAsync(CancellationToken token)
    {
        try
        {
            await ReadDiscordAsync(token);
            PushState();
            using var timer = new PeriodicTimer(WatchEvery);
            while (await timer.WaitForNextTickAsync(token))
            {
                if (_vrActive) _panel.Ensure();
                await ReadDiscordAsync(token);
                PushState();
            }
        }
        catch (OperationCanceledException)
        {
            // Плагин останавливается.
        }
    }

    // #<UNRV>
    /// <summary>Спрашивает Discord Remote: события приходят только об изменениях, а выключенный плагин о себе не сообщает.</summary>
    private async Task ReadDiscordAsync(CancellationToken token)
    {
        try
        {
            _discord = (await _context.Bus.CallAsync("cap:discord.remote", "remote.state", token: token)).AsJson<DiscordLink>();
        }
        catch (HubCallException)
        {
            _discord = null;
        }
    }

    // #<UNRV>
    private void PushState()
    {
        var ui = _context.Ui;
        if (_vrActive) ui.SetStatus("steamvr", UiLevel.Ok, Loc.T("SteamVR запущен", "SteamVR is running"));
        else ui.SetStatus("steamvr", UiLevel.Off, Loc.T("SteamVR не запущен", "SteamVR is not running"), Loc.T("панель появится вместе с ним", "the panel will start with it"));

        if (!_vrActive) ui.SetStatus("panel", UiLevel.Off, Loc.T("Панель ждёт SteamVR", "The panel waits for SteamVR"));
        else if (!_panel.IsRunning) ui.SetStatus("panel", UiLevel.Error, Loc.T("Панель не запущена", "The panel is not running"), Loc.T("причина в logs\\vr-dashboard.log", "see logs\\vr-dashboard.log"));
        else if (_visible) ui.SetStatus("panel", UiLevel.Ok, Loc.T("Панель открыта", "The panel is open"), Loc.T("ты сейчас на неё смотришь", "you are looking at it now"));
        else ui.SetStatus("panel", UiLevel.Ok, Loc.T("Панель работает", "The panel is ready"), Loc.T("её вкладка есть в меню SteamVR", "its tab is in the SteamVR menu"));

        var shown = _context.Config.Get("showDiscord", true);
        if (!shown) ui.SetStatus("discord", UiLevel.Off, Loc.T("Discord скрыт в настройках панели", "Discord is hidden in the panel settings"));
        else if (_discord is not { } discord) ui.SetStatus("discord", UiLevel.Off, "Discord", Loc.T("нужен плагин Discord Remote", "needs the Discord Remote plugin"));
        else if (discord.Authorized) ui.SetStatus("discord", UiLevel.Ok, Loc.T("Discord подключён", "Discord is connected"));
        else ui.SetStatus("discord", discord.Connected ? UiLevel.Warning : UiLevel.Off, Loc.T("Discord не готов", "Discord is not ready"), discord.Status ?? string.Empty);
    }

    // #<UNRV>
    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        yield return Ui.Page("main", Loc.T("Панель", "Panel"), "E7F4",
            Ui.Status("steamvr"),
            Ui.Status("panel"),
            Ui.Status("discord"),
            Ui.Text(Loc.T("Что показывать в панели, настраивается на соседней вкладке.", "Choose what the panel shows on the next tab."), "caption"));
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent) { }

    /// <inheritdoc/>
    public void OnLanguageChanged() => PushState();
}
