using System.Text.Json;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Presence;

/// <summary>
/// Считает состояние пользователя по активности и громкости и отдаёт его как user.presence.
/// Строку на экране рисует отдельный компаньон, которому плагин только присылает снимок.
/// </summary>
[HubPlugin]
public sealed class PresencePlugin : IHubPlugin, IDependencyAware
{
    /// <summary>Топик снимка состояния. Тело: <see cref="PresenceSnapshot"/> в JSON.</summary>
    public const string PresenceTopic = "presence.changed";

    private const string Activity = "cap:user.activity";
    private const string Audio = "cap:audio.devices";
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(2);

    private readonly PresenceEngine _engine = new();
    private readonly SemaphoreSlim _publish = new(1, 1);
    private readonly Lock _inputGate = new();
    private readonly List<PresenceChange> _history = [];
    private readonly List<IDisposable> _subscriptions = [];

    private IPluginContext _context = null!;
    private CompanionProcess? _hud;
    private StatusStore _store = null!;
    private bool _enabled = true;
    private bool _needsSound;
    private bool _volumeAvailable;
    private bool _muted;
    private double _volume;
    private bool _soundPlaying;
    private string? _process;
    private double _idleSeconds;
    private bool _vrActive;
    private PresenceSnapshot? _lastSnapshot;
    private string? _lastKey;
    private string _historyPath = string.Empty;
    private CancellationTokenSource? _stop;
    private Task? _loop;

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _store = new StatusStore(context.Config, context.Logger.Warning);
        _store.Load();
        _enabled = context.Config.Get("enabled", true);
        _needsSound = NeedsSound(_store.Statuses);
        _historyPath = Path.Combine(context.Paths.DataDir, "history.json");
        LoadHistory();

        context.Config.Changed += OnConfigChanged;
        context.Bus.Handle("presence.get", (_, _) =>
            ValueTask.FromResult(HubPayload.Json(_lastSnapshot ?? Snapshot())));
        HandleStatuses(context.Bus);
        HandleTray(context.Bus);
        context.Bus.Handle("enabled.set", (request, _) =>
        {
            _enabled = request.Payload.AsJson<EnabledRequest>()?.Enabled ?? true;
            context.Config.Set("enabled", _enabled);
            Evaluate(force: true);
            return ValueTask.FromResult(HubPayload.Empty);
        });
        context.Bus.Handle("history.get", (_, _) =>
            ValueTask.FromResult(HubPayload.Json(_history)));

        _subscriptions.Add(await context.Bus.SubscribeAsync("activity.window.changed", OnWindow, token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("activity.idle.changed", OnIdle, token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("activity.vr.changed", OnVr, token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("audio.default.changed", OnAudioDevice, token));

        _hud = new CompanionProcess(Path.Combine(context.Paths.InstallDir, "companion", "QuantumHub.PresenceHud.exe"), context);
        _hud.Ensure();

        await RefreshAllAsync(token);
        Evaluate(force: true);

        _stop = new CancellationTokenSource();
        _loop = Task.Run(() => PollAsync(_stop.Token), CancellationToken.None);
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        _context.Config.Changed -= OnConfigChanged;

        if (_stop is not null) await _stop.CancelAsync();
        if (_loop is not null) await _loop;

        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        _hud?.Dispose();
        _hud = null;
    }

    /// <summary>Провайдер перезапустился: его состояние в памяти пропало, читаем заново.</summary>
    public async Task OnDependencyRestartedAsync(string providerId, CancellationToken token)
    {
        await RefreshAllAsync(token);
        Evaluate(force: true);
    }

    // #<UNRV>
    /// <summary>Методы страницы «Статусы» и ручных статусов.</summary>
    private void HandleStatuses(IHubBus bus)
    {
        bus.Handle("statuses.get", (_, _) => ValueTask.FromResult(HubPayload.Json(_store.Statuses)));
        bus.Handle("statuses.set", (request, _) =>
        {
            // Пересчёт сделает OnConfigChanged.
            _store.Save(request.Payload.AsJson<StatusDefinition[]>());
            return ValueTask.FromResult(HubPayload.Empty);
        });
        bus.Handle("statuses.draft.get", (_, _) => ValueTask.FromResult(HubPayload.Json(_store.GetDraft())));
        bus.Handle("statuses.draft.set", (request, _) =>
        {
            _store.SetDraft(request.Payload.AsJson<StatusDefinition[]>());
            return ValueTask.FromResult(HubPayload.Empty);
        });
        bus.Handle("statuses.draft.clear", (_, _) =>
        {
            _store.ClearDraft();
            return ValueTask.FromResult(HubPayload.Empty);
        });
        bus.Handle("statuses.test", async (request, token) =>
        {
            var conditions = request.Payload.AsJson<StatusCondition[]>() ?? [];
            // Обычно звук опрашивается, только если он нужен сохранённому статусу.
            if (!_needsSound && conditions.Any(condition => condition.Kind == "sound")) await ReadSoundAsync(token);
            var inputs = Inputs();
            return HubPayload.Json(conditions.Select(condition => PresenceEngine.Holds(condition, inputs)).ToArray());
        });
        bus.Handle("manual.get", (_, _) => ValueTask.FromResult(HubPayload.Json(_store.Statuses
            .Where(status => status is { Manual: true, Enabled: true })
            .Select(status => new ManualStatus(status.Id, status.Label, status.Color, _store.ManualActive.Contains(status.Id)))
            .ToArray())));
        bus.Handle("manual.set", (request, _) =>
        {
            var manual = request.Payload.AsJson<ManualRequest>();
            _store.SetManual(manual?.Id, manual?.Active ?? false);
            return ValueTask.FromResult(HubPayload.Empty);
        });
    }

    // #<UNRV>
    /// <summary>Ручные статусы в меню трея.</summary>
    private void HandleTray(IHubBus bus)
    {
        bus.Handle(TrayMethods.Items, (_, _) => ValueTask.FromResult(HubPayload.Json(_store.Statuses
            .Where(status => status is { Manual: true, Enabled: true })
            .Select(status => new { id = status.Id, title = status.Label, @checked = _store.ManualActive.Contains(status.Id) }))));
        bus.Handle(TrayMethods.Run, (request, _) =>
        {
            var run = request.Payload.AsProto<TrayRunRequest>();
            _store.SetManual(run.EntryId, run.Checked);
            return ValueTask.FromResult(HubPayload.Empty);
        });
    }

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private void OnWindow(HubEvent e)
    {
        if (e.Payload.AsJson<ForegroundWindow>() is not { } window) return;
        lock (_inputGate) _process = window.Process;
        Evaluate();
    }

    private void OnIdle(HubEvent e)
    {
        if (e.Payload.AsJson<IdleState>() is not { } idle) return;
        lock (_inputGate) _idleSeconds = idle.IdleSeconds;
        Evaluate();
    }

    private void OnVr(HubEvent e)
    {
        if (e.Payload.AsJson<VrState>() is not { } vr) return;
        lock (_inputGate) _vrActive = vr.Active;
        Evaluate();
    }

    private void OnAudioDevice(HubEvent e) => _ = RefreshVolumeAfterChangeAsync();

    private async Task RefreshVolumeAfterChangeAsync()
    {
        await RefreshVolumeAsync(CancellationToken.None);
        Evaluate();
    }

    // #<UNRV>
    private void OnConfigChanged(string key)
    {
        // Черновик ни на что не влияет, пока его не сохранят.
        if (key == StatusStore.DraftKey) return;
        if (key is StatusStore.StatusesKey or StatusStore.ManualKey)
        {
            _store.Load();
            _needsSound = NeedsSound(_store.Statuses);
        }

        _enabled = _context.Config.Get("enabled", true);
        Evaluate(force: true);
    }

    private async Task PollAsync(CancellationToken token)
    {
        try
        {
            var tick = 0;
            while (!token.IsCancellationRequested)
            {
                await RefreshVolumeAsync(token);
                if (tick % 2 == 0) await RefreshIdleAsync(token);
                if (_needsSound) await RefreshSoundAsync(token);
                if (tick % 5 == 0) await RefreshActivityAsync(token);

                Evaluate();
                tick++;
                await Task.Delay(TimeSpan.FromSeconds(1), token);
            }
        }
        catch (OperationCanceledException)
        {
            // Плагин останавливается.
        }
    }

    private async Task RefreshAllAsync(CancellationToken token)
    {
        await RefreshVolumeAsync(token);
        await RefreshSoundAsync(token);
        await RefreshActivityAsync(token);
    }

    private async Task RefreshVolumeAsync(CancellationToken token)
    {
        var volume = (await TryCallAsync(Audio, "volume.get", token))?.AsJson<VolumeInfo>();
        lock (_inputGate)
        {
            _volumeAvailable = volume?.Available ?? false;
            _volume = volume?.Level ?? 0;
            _muted = volume?.Muted ?? false;
        }
    }

    private async Task RefreshSoundAsync(CancellationToken token)
    {
        if (_needsSound) await ReadSoundAsync(token);
    }

    private async Task ReadSoundAsync(CancellationToken token)
    {
        var sessions = (await TryCallAsync(Audio, "sessions.list", token))?.AsJson<List<AudioSessionInfo>>();
        var playing = sessions?.Any(session => !session.Muted && session.Peak > 0.001) ?? false;
        lock (_inputGate) _soundPlaying = playing;
    }

    private async Task RefreshIdleAsync(CancellationToken token)
    {
        var idle = (await TryCallAsync(Activity, "idle.get", token))?.AsJson<IdleState>();
        if (idle is null) return;
        lock (_inputGate) _idleSeconds = idle.IdleSeconds;
    }

    private async Task RefreshActivityAsync(CancellationToken token)
    {
        var window = (await TryCallAsync(Activity, "window.current", token))?.AsJson<ForegroundWindow>();
        var idle = (await TryCallAsync(Activity, "idle.get", token))?.AsJson<IdleState>();
        var vr = (await TryCallAsync(Activity, "vr.get", token))?.AsJson<VrState>();

        lock (_inputGate)
        {
            if (window is not null) _process = window.Process;
            if (idle is not null) _idleSeconds = idle.IdleSeconds;
            if (vr is not null) _vrActive = vr.Active;
        }
    }

    private async Task<HubPayload?> TryCallAsync(string target, string method, CancellationToken token)
    {
        try
        {
            return await _context.Bus.CallAsync(target, method, timeout: CallTimeout, token: token);
        }
        catch (Exception ex) when (ex is HubCallException or TimeoutException or OperationCanceledException)
        {
            return null;
        }
    }

    private PresenceSnapshot Snapshot()
    {
        // Движок хранит состояние, поэтому считать на нём можно только по очереди.
        lock (_inputGate) return _engine.Evaluate(_store.Statuses, Inputs(), _enabled, HudSettings());
    }

    private PresenceInputs Inputs()
    {
        lock (_inputGate)
        {
            return new PresenceInputs(_volume, _volumeAvailable, _muted, _soundPlaying,
                _process, _idleSeconds, _vrActive, Now(), _store.ManualActive);
        }
    }

    private void Evaluate(bool force = false)
    {
        var snapshot = Snapshot();
        _ = PublishAsync(snapshot, force);
    }

    private async Task PublishAsync(PresenceSnapshot snapshot, bool force)
    {
        await _publish.WaitAsync();
        try
        {
            var key = Key(snapshot);
            if (!force && key == _lastKey) return;
            _lastKey = key;

            var hadSnapshot = _lastSnapshot is not null;
            var primaryChanged = (hadSnapshot ? _lastSnapshot!.Primary?.Id : null) != snapshot.Primary?.Id;
            var changed = primaryChanged && (hadSnapshot || snapshot.Primary is not null);
            _lastSnapshot = snapshot;

            if (changed) Record(snapshot.Primary);
            await _context.Bus.PublishAsync(PresenceTopic, HubPayload.Json(snapshot));
        }
        catch (Exception ex) when (ex is HubCallException or IOException or ObjectDisposedException)
        {
            // Хаб останавливается: событие уже никому не нужно.
            _context.Logger.Debug($"presence.changed: {ex.Message}");
        }
        finally
        {
            _publish.Release();
        }
    }

    private static string Key(PresenceSnapshot snapshot) =>
        $"{snapshot.Enabled}|{snapshot.Primary?.Id}|{snapshot.Primary?.Label}|{snapshot.Primary?.Color}|" +
        string.Join(';', snapshot.Badges.Select(badge => $"{badge.Id}:{badge.Label}:{badge.Color}")) +
        $"|{snapshot.Hud.MarginRight}:{snapshot.Hud.MarginBottom}:{snapshot.Hud.MaxBadges}:{snapshot.Hud.HideInFullscreen}";

    private void Record(PresenceItem? primary)
    {
        _history.Insert(0, new PresenceChange(Now(), primary?.Id, primary?.Label));
        if (_history.Count > 5) _history.RemoveRange(5, _history.Count - 5);
        SaveHistory();
    }

    private void LoadHistory()
    {
        try
        {
            if (!File.Exists(_historyPath)) return;
            var items = JsonSerializer.Deserialize<List<PresenceChange>>(File.ReadAllText(_historyPath), HubPayload.JsonOptions);
            if (items is not null) _history.AddRange(items.Take(5));
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _context.Logger.Warning(Loc.T($"Не удалось прочитать историю: {ex.Message}", $"Could not read the history: {ex.Message}"));
        }
    }

    private void SaveHistory()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_historyPath)!);
            File.WriteAllText(_historyPath, JsonSerializer.Serialize(_history, HubPayload.JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _context.Logger.Warning(Loc.T($"Не удалось сохранить историю: {ex.Message}", $"Could not save the history: {ex.Message}"));
        }
    }

    private PresenceHudSettings HudSettings() => new(
        (int)Math.Clamp(_context.Config.Get("marginRight", 20d), 0d, 400d),
        (int)Math.Clamp(_context.Config.Get("marginBottom", 8d), 0d, 100d),
        (int)Math.Clamp(_context.Config.Get("maxBadges", 3d), 0d, 8d),
        _context.Config.Get("hideInFullscreen", true));

    private static bool NeedsSound(IEnumerable<StatusDefinition> definitions) =>
        definitions.Any(definition => definition.Enabled && !definition.Manual
            && (definition.Conditions ?? []).Any(condition => condition.Kind == "sound"));
}
