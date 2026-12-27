using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;
using QuantumHub.Plugin.Discord.Presence;

namespace QuantumHub.Plugin.Discord;

/// <summary>Запрос методов сессии без аргументов.</summary>
/// <param name="Key">Имя аппа внутри плагина.</param>
public sealed record SessionKeyRequest(string? Key);

/// <summary>Запрос session.command.</summary>
/// <param name="Key">Имя аппа внутри плагина.</param>
/// <param name="Cmd">Команда Discord RPC.</param>
/// <param name="Args">Аргументы.</param>
/// <param name="Evt">Имя события для SUBSCRIBE и UNSUBSCRIBE.</param>
public sealed record SessionCommandRequest(string? Key, string? Cmd, JsonObject? Args, string? Evt);

/// <summary>Запрос session.subscribe и session.unsubscribe.</summary>
/// <param name="Key">Имя аппа внутри плагина.</param>
/// <param name="Evt">Имя события.</param>
/// <param name="Args">Аргументы, например channel_id.</param>
public sealed record SessionSubscribeRequest(string? Key, string? Evt, JsonObject? Args);

/// <summary>Тело события discord.ipc.state.</summary>
/// <param name="App">Id аппа.</param>
/// <param name="State">Состояние его сессии.</param>
public sealed record SessionStateEvent(string App, SessionState State);

/// <summary>Тело события discord.ipc.event.</summary>
/// <param name="App">Id аппа, чья сессия получила событие.</param>
/// <param name="Name">Имя события Discord.</param>
/// <param name="Data">Данные как есть.</param>
public sealed record SessionEvent(string App, string Name, JsonNode? Data);

/// <summary>Запрос apps.enable.</summary>
/// <param name="Id">Полный id аппа.</param>
/// <param name="Enabled">Включён ли он.</param>
public sealed record AppEnableRequest(string Id, bool Enabled);

/// <summary>Запрос apps.duration.</summary>
/// <param name="Id">Полный id аппа.</param>
/// <param name="Seconds">Своё время показа. Пусто или 0 возвращает время, которое просит апп.</param>
public sealed record AppDurationRequest(string Id, double? Seconds);

/// <summary>Ответ app.register и session.open.</summary>
/// <param name="Id">Полный id аппа.</param>
public sealed record AppRegistered(string Id);

/// <summary>
/// Ядро Discord: библиотека, к которой подключаются аппы из других плагинов. Своих функций у неё нет, только две вещи:
/// <list type="bullet">
/// <item>discord.ipc — сессии IPC: апп приходит со своим Client ID и scope, а ядро держит соединение, авторизацию,
/// подписки и передаёт команды и события. Логика в <see cref="SessionHost"/> и <see cref="DiscordSession"/>.</item>
/// <item>discord.presence — конвейер Rich Presence: кого из аппов и сколько показывать. Логика в <see cref="PresenceService"/>.</item>
/// </list>
/// На странице ядра только список аппов, а на странице настроек только общие настройки.
/// </summary>
[HubPlugin]
public sealed class DiscordPlugin : IHubPlugin, IUiProvider
{
    /// <summary>Топик смены состояния сессии. Тело: <see cref="SessionStateEvent"/>.</summary>
    public const string SessionStateTopic = "discord.ipc.state";

    /// <summary>Топик событий Discord из сессий. Тело: <see cref="SessionEvent"/>.</summary>
    public const string SessionEventTopic = "discord.ipc.event";

    /// <summary>Топик изменения конвейера. Тело: <see cref="PresenceSnapshot"/>.</summary>
    public const string PresenceTopic = "discord.presence.changed";

    private const string EnablePrefix = "enable:";
    private const string DurationPrefix = "duration:";

    private IPluginContext _context = null!;
    private ConfigPresencePolicy _policy = null!;
    private SessionHost _sessions = null!;
    private PresenceService _presence = null!;
    private readonly List<IDisposable> _subscriptions = [];
    private CancellationTokenSource? _stop;
    private Task? _presenceLoop;
    private readonly ConnectionWatch _watch = new();
    private readonly Lock _noticeGate = new();
    private CancellationTokenSource? _pendingLoss;

    /// <summary>Ключ окошка о связи с Discord: новое сообщение заменяет старое.</summary>
    private const string NoticeKey = "discord.ipc";

    /// <summary>
    /// Сколько ждать, прежде чем сообщить о потере связи. Переподключение по кнопке и короткие сбои Discord укладываются в это
    /// время, и тогда сообщать не о чем.
    /// </summary>
    public static readonly TimeSpan LossGrace = TimeSpan.FromSeconds(5);

    /// <summary>Работает ли плагин с таким состоянием. Аппы остальных закрываются.</summary>
    /// <param name="state">Состояние плагина.</param>
    public static bool IsAlive(PluginState state) => state is PluginState.Running or PluginState.Starting;

    private void OnStateChanged(string id, SessionState state)
    {
        _ = _context.Bus.PublishAsync(SessionStateTopic, HubPayload.Json(new SessionStateEvent(id, state)));

        var wanted = _context.Config.Get("autoConnect", true) && _sessions.Snapshot().Any(view => _policy.IsEnabled(view.Id));
        switch (_watch.Observe(id, state.Connected, wanted))
        {
            case ConnectionChange.Connected:
                lock (_noticeGate)
                {
                    // Связь вернулась раньше, чем о её потере успели сообщить: для человека ничего не случилось.
                    if (_pendingLoss is { } pending)
                    {
                        pending.Cancel();
                        _pendingLoss = null;
                        return;
                    }
                }

                if (_context.Config.Get("notifyConnect", true))
                    _ = NotifyAsync(Loc.T("Discord подключён", "Discord connected"), ConnectedApps());
                break;

            case ConnectionChange.Disconnected:
                if (!_context.Config.Get("notifyDisconnect", true)) break;
                var cancel = new CancellationTokenSource();
                lock (_noticeGate)
                {
                    _pendingLoss?.Cancel();
                    _pendingLoss = cancel;
                }

                _ = NotifyLossAsync(cancel);
                break;
        }
    }

    private async Task NotifyLossAsync(CancellationTokenSource cancel)
    {
        try
        {
            await Task.Delay(LossGrace, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_noticeGate)
        {
            if (_pendingLoss != cancel) return;
            _pendingLoss = null;
        }

        await NotifyAsync(Loc.T("Связь с Discord потеряна", "Lost connection to Discord"),
            Loc.T("Аппы подключатся сами, когда он снова запустится", "Apps reconnect by themselves when it starts again"));
    }

    private string ConnectedApps() => string.Join(", ", _sessions.Snapshot().Where(view => view.State.Connected).Select(view => view.Name));

    private async Task NotifyAsync(string title, string subtitle)
    {
        try
        {
            await _context.Bus.CallAsync("cap:ui.notifications", "notify.show", HubPayload.Json(new { key = NoticeKey, title, subtitle, capture = _context.Config.Get("noticeCapture", "default") }));
        }
        catch (Exception ex) when (ex is HubCallException or TimeoutException or OperationCanceledException)
        {
            // Уведомлений нет или они выключены: связь с Discord от этого не зависит.
        }
    }

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        var connector = new NamedPipeDiscordConnector();
        _policy = new ConfigPresencePolicy(context.Config);
        _sessions = new SessionHost(connector, new HttpTokenService(), id => new ProtectedTokenStore(context.Config, id),
            id => context.Config.Get("autoConnect", true) && _policy.IsEnabled(id), Task.Delay, context.Logger.Info);
        _presence = new PresenceService(new PresenceRegistry(), _policy,
            new DiscordPresenceSink(connector, TimeProvider.System, Environment.ProcessId, context.Logger.Info),
            TimeProvider.System, () => context.Config.Get("presenceEnabled", true));

        _sessions.StateChanged += OnStateChanged;
        _sessions.Event += (id, name, data) => _ = context.Bus.PublishAsync(SessionEventTopic, HubPayload.Json(new SessionEvent(id, name, data)));
        _sessions.Changed += PushApps;
        _presence.Changed += OnPresenceChanged;
        context.Config.Changed += OnConfigChanged;

        HandleSessions();
        HandlePresence();

        // Апп живёт, пока жив тот, кто его принёс.
        _subscriptions.Add(await context.Bus.SubscribeAsync("hub.plugin.state", e =>
        {
            var info = e.Payload.AsProto<PluginInfo>();
            if (!IsAlive(info.State)) _ = ForgetOwnerAsync(info.Manifest.Id, false);
        }, token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("hub.plugin.removed", e => _ = ForgetOwnerAsync(e.Payload.AsText(), true), token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("hub.session.disconnected", e =>
            _ = ForgetOwnerAsync(e.Payload.AsProto<SessionInfo>().ClientId, false), token));

        PushApps();
        _stop = new CancellationTokenSource();
        _presenceLoop = Task.Run(() => _presence.RunAsync(_stop.Token), CancellationToken.None);
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        _context.Config.Changed -= OnConfigChanged;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        if (_stop is not null) await _stop.CancelAsync();
        if (_presenceLoop is not null) await _presenceLoop;
        lock (_noticeGate) _pendingLoss?.Cancel();
        await _sessions.CloseAllAsync();
    }

    /// <summary>Убирает аппы владельца. Если плагин удалён совсем, стираются и токены его аппов.</summary>
    private async Task ForgetOwnerAsync(string owner, bool removed)
    {
        _presence.Registry.RemoveOwner(owner);
        foreach (var view in _sessions.Snapshot().Where(view => view.Owner == owner)) _watch.Forget(view.Id);
        await _sessions.RemoveOwnerAsync(owner);
        if (!removed) return;

        var prefix = ProtectedTokenStore.Prefix + owner + "/";
        foreach (var key in _context.Config.Snapshot().Select(pair => pair.Key).Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            _context.Config.Set(key, string.Empty);
    }

    /// <summary>Сессии IPC: возможность discord.ipc. Владельца называет хаб, поэтому чужую сессию не тронуть.</summary>
    private void HandleSessions()
    {
        _context.Bus.Handle("session.open", (request, _) =>
        {
            var open = Parse<SessionRequest>(request.Payload);
            var app = Checked(() => _sessions.Open(request.Source, open));
            return ValueTask.FromResult(HubPayload.Json(new AppRegistered(app.Id)));
        });
        _context.Bus.Handle("session.close", async (request, _) =>
        {
            var key = Optional<SessionKeyRequest>(request.Payload)?.Key;
            _watch.Forget(PresenceApp.MakeId(request.Source, key));
            await _sessions.CloseAsync(request.Source, key);
            return HubPayload.Empty;
        });
        _context.Bus.Handle("session.state", (request, _) =>
            ValueTask.FromResult(HubPayload.Json(Session(request).State)));
        _context.Bus.Handle("sessions.list", (_, _) => ValueTask.FromResult(HubPayload.Json(_sessions.Snapshot())));

        Run("session.authorize", request => Session(request).AuthorizeAsync());
        Run("session.reconnect", request => Session(request).ReconnectAsync());
        Run("session.subscribe", request =>
        {
            var subscribe = Parse<SessionSubscribeRequest>(request.Payload);
            return Session(request).SubscribeAsync(Required(subscribe.Evt, "evt"), subscribe.Args);
        });
        Run("session.unsubscribe", request =>
        {
            var subscribe = Parse<SessionSubscribeRequest>(request.Payload);
            return Session(request).UnsubscribeAsync(Required(subscribe.Evt, "evt"), subscribe.Args);
        });
        _context.Bus.Handle("session.command", async (request, _) =>
        {
            var command = Parse<SessionCommandRequest>(request.Payload);
            var session = Session(request);
            return HubPayload.Json(await Guard(() => session.CommandAsync(Required(command.Cmd, "cmd"), command.Args, command.Evt)));
        });
    }

    private DiscordSession Session(HubRequest request) =>
        Checked(() => _sessions.Get(request.Source, Optional<SessionKeyRequest>(request.Payload)?.Key));

    /// <summary>Конвейер Rich Presence: возможность discord.presence.</summary>
    private void HandlePresence()
    {
        var registry = _presence.Registry;
        _context.Bus.Handle("app.register", (request, _) =>
        {
            var registration = Parse<PresenceRegistration>(request.Payload);
            var app = Checked(() => registry.Register(request.Source, registration));
            return ValueTask.FromResult(HubPayload.Json(new AppRegistered(app.Id)));
        });
        _context.Bus.Handle("app.update", (request, _) =>
        {
            var update = Optional<PresenceUpdate>(request.Payload);
            Checked(() => registry.SetActivity(request.Source, update?.Key, update?.Activity));
            return ValueTask.FromResult(HubPayload.Empty);
        });
        _context.Bus.Handle("app.clear", (request, _) =>
        {
            Checked(() => registry.SetActivity(request.Source, Optional<PresenceKeyRequest>(request.Payload)?.Key, null));
            return ValueTask.FromResult(HubPayload.Empty);
        });
        _context.Bus.Handle("app.unregister", (request, _) =>
        {
            registry.Unregister(request.Source, Optional<PresenceKeyRequest>(request.Payload)?.Key);
            return ValueTask.FromResult(HubPayload.Empty);
        });

        _context.Bus.Handle("apps.list", (_, _) => ValueTask.FromResult(HubPayload.Json(_presence.Snapshot)));
        _context.Bus.Handle("apps.enable", (request, _) =>
        {
            var enable = Parse<AppEnableRequest>(request.Payload);
            _policy.SetEnabled(Required(enable.Id, "id"), enable.Enabled);
            return ValueTask.FromResult(HubPayload.Empty);
        });
        _context.Bus.Handle("apps.duration", (request, _) =>
        {
            var duration = Parse<AppDurationRequest>(request.Payload);
            _policy.SetDuration(Required(duration.Id, "id"), duration.Seconds);
            return ValueTask.FromResult(HubPayload.Empty);
        });
    }

    private static string Required(string? value, string field) =>
        string.IsNullOrWhiteSpace(value) ? throw new HubCallException(StatusCode.InvalidArgument, Loc.T($"Нужно поле {field}.", $"The {field} field is required.")) : value;

    private static T Parse<T>(HubPayload payload) =>
        Optional<T>(payload) ?? throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Пустой запрос.", "Empty request."));

    private static T? Optional<T>(HubPayload payload)
    {
        if (payload.IsEmpty) return default;
        try
        {
            return payload.AsJson<T>();
        }
        catch (JsonException ex)
        {
            throw new HubCallException(StatusCode.InvalidArgument, ex.Message);
        }
    }

    /// <summary>Ошибки реестров становятся ошибками вызова.</summary>
    private static T Checked<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (ArgumentException ex)
        {
            throw new HubCallException(StatusCode.InvalidArgument, ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            throw new HubCallException(StatusCode.NotFound, ex.Message);
        }
    }

    private static void Checked(Action action) => Checked(() =>
    {
        action();
        return true;
    });

    private void Run(string method, Func<HubRequest, Task> action) => _context.Bus.Handle(method, async (request, _) =>
    {
        await Guard(async () =>
        {
            await action(request);
            return null;
        });
        return HubPayload.Empty;
    });

    /// <summary>Ошибки Discord становятся ошибками вызова: тот, кто вызвал, поймёт, что делать.</summary>
    private static async Task<JsonNode?> Guard(Func<Task<JsonNode?>> action)
    {
        try
        {
            return await action();
        }
        catch (DiscordRpcException ex)
        {
            throw new HubCallException(StatusCode.FailedPrecondition, ex.Message);
        }
        catch (HttpRequestException ex)
        {
            throw new HubCallException(StatusCode.Unavailable, ex.Message);
        }
        catch (TimeoutException)
        {
            throw new HubCallException(StatusCode.Timeout, Loc.T("Discord не ответил вовремя.", "Discord did not answer in time."));
        }
    }

    private void OnConfigChanged(string key)
    {
        var policy = _policy.OnChanged(key);
        if (policy || key == "autoConnect") _sessions.Refresh();
        if (policy || key == "presenceEnabled") _presence.Wake();
        if (policy) PushApps();
    }

    private void OnPresenceChanged(bool structural)
    {
        PushApps();
        if (structural) _ = _context.Bus.PublishAsync(PresenceTopic, HubPayload.Json(_presence.Snapshot));
    }

    /// <summary>Апп на странице: сессия, показ или и то и другое под одним id.</summary>
    private sealed record AppRow(string Id, string Name, string Owner, string ClientId, SessionView? Session, PresenceAppView? Presence);

    private List<AppRow> Rows()
    {
        var sessions = _sessions.Snapshot().ToDictionary(view => view.Id);
        var presence = _presence.Snapshot.Apps.ToDictionary(view => view.Id);
        return sessions.Keys.Union(presence.Keys).Select(id =>
        {
            var session = sessions.GetValueOrDefault(id);
            var shown = presence.GetValueOrDefault(id);
            return new AppRow(id, session?.Name ?? shown!.Name, session?.Owner ?? shown!.Owner, session?.ClientId ?? shown!.ClientId, session, shown);
        }).ToList();
    }

    private void PushApps()
    {
        var snapshot = _presence.Snapshot;
        var ui = _context.Ui;
        var rows = Rows();
        var names = rows.ToDictionary(row => row.Id, row => row.Name);
        string Name(string id) => names.GetValueOrDefault(id) ?? id;

        ui.Set("presence.pipeline", !snapshot.Enabled
            ? Loc.T("Показ выключен", "Presence is off")
            : snapshot.Slots.Count == 0
                ? Loc.T("Сейчас нечего показывать", "Nothing to show right now")
                : string.Join('\n', snapshot.Slots.Select(slot =>
                {
                    var line = $"{PresenceSlots.Title(PresenceSlots.Parse(slot.Slot))}: {Name(slot.Current)}";
                    if (slot.RemainingSeconds is { } left) line += Loc.T($" (ещё {left:0} с)", $" ({left:0} s left)");
                    if (slot.Waiting.Count > 0) line += Loc.T(" → дальше ", " → next ") + string.Join(", ", slot.Waiting.Select(Name));
                    return line;
                })));

        foreach (var row in rows)
        {
            ui.Set($"app:{row.Id}:enabled", _policy.IsEnabled(row.Id) ? "true" : "false");
            ui.Set($"app:{row.Id}:duration", (_policy.OverrideOf(row.Id) ?? 0).ToString(CultureInfo.InvariantCulture));
            ui.Set($"app:{row.Id}:status", Describe(row));
        }
    }

    private static string Describe(AppRow row)
    {
        var parts = new List<string>();
        if (row.Session is { } session)
            parts.Add($"IPC: {(session.State.Status.Length > 0 ? session.State.Status : Loc.T("подключается", "connecting"))}");
        if (row.Presence is { } presence) parts.Add($"Rich Presence: {Describe(presence)}");
        return string.Join('\n', parts);
    }

    /// <summary>Строка состояния показа аппа.</summary>
    /// <param name="app">Апп.</param>
    public static string Describe(PresenceAppView app)
    {
        var status = !app.Enabled ? Loc.T("выключен", "off")
            : !app.HasActivity ? Loc.T("нечего показывать", "nothing to show")
            : app.Showing ? app.Connection
            : Loc.T("ждёт очереди", "waiting for its turn");
        var text = string.Join(" · ", new[] { app.Details, app.State }.Where(line => !string.IsNullOrEmpty(line)));
        return text.Length == 0 ? status : $"{status}: {text}";
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        var page = Ui.Page("apps", Loc.T("Приложения", "Apps"), "E8F2",
            Ui.Text(Loc.T(
                "Ядро Discord ничего не делает само: аппы приходят из других плагинов со своими Client ID, а ядро держит их соединения и очередь Rich Presence.",
                "The Discord core does nothing by itself: apps come from other plugins with their own Client IDs, and the core keeps their connections and the Rich Presence queue."),
                "caption"),
            Ui.Text(Loc.T("Rich Presence сейчас", "Rich Presence now"), "subtitle"),
            Ui.BoundText("presence.pipeline", "mono"),
            Ui.Text(Loc.T("Подключённые аппы", "Connected apps"), "subtitle"));

        var rows = Rows();
        if (rows.Count == 0)
        {
            page.Root.Children.Add(Ui.Text(Loc.T(
                "Пока ни одного. Поставь плагин-апп, например Discord Remote или Discord Status, и он появится здесь сам.",
                "None yet. Install an app plugin, for example Discord Remote or Discord Status, and it shows up here by itself.")));
        }

        foreach (var row in rows)
        {
            var kinds = new List<string>();
            if (row.Session is not null) kinds.Add("IPC");
            if (row.Presence is { } shown) kinds.Add($"Rich Presence · {PresenceSlots.Title(PresenceSlots.Parse(shown.Slot))}");
            page.Root.Children.Add(Ui.Card(row.Name, $"{string.Join(", ", kinds)} · {row.Owner} · Client ID {row.ClientId}",
                Ui.Toggle(EnablePrefix + row.Id).Bind("value", $"app:{row.Id}:enabled")));
            page.Root.Children.Add(Ui.BoundText($"app:{row.Id}:status", "caption"));

            if (row.Presence is not { } presence) continue;
            var requested = presence.RequestedSeconds is { } seconds
                ? Loc.T($"0 — как просит апп: {seconds:0} с.", $"0 means what the app asks for: {seconds:0} s.")
                : Loc.T("0 — время по умолчанию из настроек.", "0 means the default from the settings.");
            page.Root.Children.Add(Ui.Card(Loc.T("Секунд на позиции", "Seconds in the slot"), requested,
                Ui.Node("number", DurationPrefix + row.Id).Bind("value", $"app:{row.Id}:duration")));
        }

        yield return page;
    }

    /// <inheritdoc/>
    public void OnLanguageChanged() => PushApps();

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        if (uiEvent.NodeId.StartsWith(EnablePrefix, StringComparison.Ordinal))
        {
            _policy.SetEnabled(uiEvent.NodeId[EnablePrefix.Length..], uiEvent.Value == "true");
        }
        else if (uiEvent.NodeId.StartsWith(DurationPrefix, StringComparison.Ordinal) &&
                 double.TryParse(uiEvent.Value, CultureInfo.InvariantCulture, out var seconds))
        {
            _policy.SetDuration(uiEvent.NodeId[DurationPrefix.Length..], seconds);
        }
    }
}
