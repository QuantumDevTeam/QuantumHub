using System.Text.Json;
using System.Text.Json.Nodes;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Links;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.DiscordRemote;

/// <summary>Запрос voice.mute и voice.deafen.</summary>
/// <param name="Value">Новое значение. Если его нет, состояние переключается.</param>
public sealed record VoiceRequest(bool? Value);

/// <summary>Запрос channel.join.</summary>
/// <param name="ChannelId">Id голосового канала.</param>
public sealed record JoinRequest(string? ChannelId);

// #<UNRV>
/// <summary>Запрос stream.start.</summary>
/// <param name="Pid">Программа, чьё окно показать.</param>
public sealed record StreamRequest(int? Pid);

/// <summary>Ответ действий пульта.</summary>
/// <param name="Outcome">"done", "nothing" или "rejoined".</param>
public sealed record RemoteResult(string Outcome);

/// <summary>Событие ядра о сессии.</summary>
/// <param name="App">Id аппа.</param>
/// <param name="State">Состояние.</param>
public sealed record CoreSessionEvent(string App, CoreSession State);

/// <summary>Событие Discord из сессии.</summary>
/// <param name="App">Id аппа.</param>
/// <param name="Name">Имя события.</param>
/// <param name="Data">Данные.</param>
public sealed record CoreDiscordEvent(string App, string Name, JsonNode? Data);

/// <summary>Нажатие на кнопку в окошке уведомлений.</summary>
/// <param name="Key">Ключ окошка.</param>
/// <param name="Action">Id кнопки.</param>
public sealed record NoticeClick(string? Key, string? Action);

/// <summary>
/// Discord Remote: апп для ядра Discord. Со своим Client ID, Secret и scope открывает сессию в ядре и даёт всё, что связано с
/// голосом: пользователь, мьют, звук, канал с участниками, пинг, демка, авторизация. Кнопками, ссылками и через discord.remote.
/// </summary>
[HubPlugin]
public sealed class DiscordRemotePlugin : IHubPlugin, IDependencyAware, IUiProvider
{
    /// <summary>Топик изменения состояния пульта. Тело: <see cref="RemoteState"/>.</summary>
    public const string StateTopic = "discord.remote.changed";

    /// <summary>Scope по умолчанию: голос, демка и имя пользователя.</summary>
    public const string DefaultScopes = "rpc rpc.voice.read rpc.voice.write rpc.screenshare.read rpc.screenshare.write identify";

    private static readonly string[] SessionKeys = ["clientId", "clientSecret", "redirectUri", "scopes"];

    private IPluginContext _context = null!;
    private IRemoteSession _session = null!;
    private VoiceTracker _voice = null!;
    private DiscordRemote _remote = null!;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly SemaphoreSlim _open = new(1, 1);
    private string _appId = string.Empty;
    private int _authShown;

    /// <summary>Ключ окошка с просьбой авторизоваться.</summary>
    private const string AuthKey = "discord.remote.auth";

    /// <summary>Значение из параметра state. Параметры ссылки мог написать кто угодно, поэтому незнакомое значение отвергается.</summary>
    /// <param name="link">Запрос.</param>
    /// <returns>Новое значение или <see langword="null"/>, чтобы переключить.</returns>
    public static bool? LinkState(LinkRunRequest link) => link.Params.GetValueOrDefault("state") switch
    {
        null or "toggle" => null,
        "on" => true,
        "off" => false,
        _ => throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Параметр state: on, off или toggle.", "The state parameter is on, off or toggle.")),
    };

    /// <summary>Имя исхода для API.</summary>
    /// <param name="outcome">Исход.</param>
    public static RemoteResult Result(RemoteOutcome outcome) => new(outcome.ToString().ToLowerInvariant());

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _appId = context.Manifest.Id + "/main";
        _session = new BusRemoteSession(context.Bus);
        _voice = new VoiceTracker(_session, context.Logger.Info);
        _remote = new DiscordRemote(_session, _voice, () => context.Config.Get("allowRejoin", true));
        _voice.Changed += OnVoiceChanged;

        Handle("remote.state", _ => Task.FromResult(_voice.State));
        Handle("voice.mute", async payload => await Done(_remote.MuteAsync(Parse<VoiceRequest>(payload)?.Value)));
        Handle("voice.deafen", async payload => await Done(_remote.DeafenAsync(Parse<VoiceRequest>(payload)?.Value)));
        Handle("channel.join", async payload =>
        {
            var id = Parse<JoinRequest>(payload)?.ChannelId;
            if (string.IsNullOrWhiteSpace(id)) throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Нужен channelId.", "channelId is required."));
            return await Done(_remote.JoinAsync(id));
        });
        Handle("channel.leave", async _ => Result(await _remote.LeaveAsync()));
        // #<UNRV>
        Handle("stream.start", async payload => Result(await _remote.StartStreamAsync(Parse<StreamRequest>(payload)?.Pid
            ?? throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Нужен pid.", "pid is required.")))));
        Handle("stream.stop", async _ => Result(await _remote.StopStreamAsync()));
        Handle("stream.leave", async _ => Result(await _remote.StopWatchingAsync()));
        Handle("authorize", async _ => await Done(_remote.AuthorizeAsync()));
        Handle("reconnect", async _ => await Done(_remote.ReconnectAsync()));

        context.Bus.Handle(HubLink.RunMethod, async (request, _) =>
        {
            var link = request.Payload.AsProto<LinkRunRequest>();
            await Guard(() => RunLinkAsync(link));
            return HubPayload.Empty;
        });

        _subscriptions.Add(await context.Bus.SubscribeAsync("discord.ipc.state", e =>
        {
            if (e.Payload.AsJson<CoreSessionEvent>() is { } update && update.App == _appId) _ = Safely(_voice.OnSessionAsync(update.State));
        }, token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("discord.ipc.event", e =>
        {
            if (e.Payload.AsJson<CoreDiscordEvent>() is { } update && update.App == _appId) _ = Safely(_voice.OnEventAsync(update.Name, update.Data));
        }, token));
        _subscriptions.Add(await context.Bus.SubscribeAsync("notify.action", e =>
        {
            if (e.Payload.AsJson<NoticeClick>() is { Key: AuthKey, Action: "authorize" }) _ = ReportAsync(_remote.AuthorizeAsync());
        }, token));

        context.Config.Changed += OnConfigChanged;
        await MigrateAsync();
        await OpenAsync();
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        _context.Config.Changed -= OnConfigChanged;
        foreach (var subscription in _subscriptions) subscription.Dispose();

        // Ядро и само закроет сессию, когда увидит остановку, но так соединение освобождается сразу.
        try
        {
            await _context.Bus.CallAsync(BusRemoteSession.Core, "session.close", HubPayload.Json(new { }), TimeSpan.FromSeconds(5), token);
        }
        catch (Exception ex) when (ex is HubCallException or OperationCanceledException)
        {
            // Ядра уже нет.
        }
    }

    /// <summary>Ядро перезапущено и забыло сессию: открываем заново.</summary>
    /// <inheritdoc/>
    public Task OnDependencyRestartedAsync(string providerId, CancellationToken token) => OpenAsync();

    private void OnConfigChanged(string key)
    {
        if (SessionKeys.Contains(key)) _ = OpenAsync();
    }

    /// <summary>
    /// Discord 1.x хранил Client ID и Secret в своих настройках. Пульт забирает их один раз, чтобы после обновления не
    /// вводить заново. Токены не переносятся: авторизоваться придётся ещё раз.
    /// </summary>
    private async Task MigrateAsync()
    {
        if (_context.Config.Get("clientId", string.Empty) is { Length: > 0 } || _context.Config.Get("migrated", false)) return;
        _context.Config.Set("migrated", true);
        try
        {
            var value = await _context.Bus.CallAsync<ConfigValue>("hub", "hub.config.get", new ConfigGetRequest { PluginId = "qh.discord" });
            if (value.Json.Length == 0 || JsonNode.Parse(value.Json) is not JsonObject old) return;
            if (old["clientId"] is JsonValue id && id.TryGetValue<string>(out var clientId) && clientId.Length > 0)
            {
                if (old["clientSecret"] is JsonValue secret && secret.TryGetValue<string>(out var text)) _context.Config.Set("clientSecret", text);
                if (old["redirectUri"] is JsonValue redirect && redirect.TryGetValue<string>(out var uri)) _context.Config.Set("redirectUri", uri);
                _context.Config.Set("clientId", clientId);
                _context.Logger.Info(Loc.T("Client ID и Secret перенесены из настроек Discord 1.x.", "The Client ID and Secret were moved over from the Discord 1.x settings."));
            }
        }
        catch (Exception ex) when (ex is HubCallException or JsonException)
        {
            // Переносить нечего.
        }
    }

    /// <summary>Открывает сессию в ядре с текущими настройками или закрывает её, если Client ID нет.</summary>
    private async Task OpenAsync()
    {
        await _open.WaitAsync();
        try
        {
            var config = _context.Config;
            var parsed = AppCredentials.Parse(config.Get("scopes", DefaultScopes));
            var clientId = config.Get("clientId", string.Empty)!.Trim();
            if (clientId.Length == 0 && parsed.ClientId is { } fromUrl) clientId = fromUrl;
            var redirect = config.Get("redirectUri", string.Empty)!.Trim();
            if (redirect.Length == 0) redirect = parsed.RedirectUri ?? "http://127.0.0.1";

            if (clientId.Length == 0)
            {
                await _context.Bus.CallAsync(BusRemoteSession.Core, "session.close", HubPayload.Json(new { }));
                _voice.Reset(Loc.T("Укажи Client ID своего приложения Discord в настройках", "Set the Client ID of your Discord application in the settings"));
                return;
            }

            await _context.Bus.CallAsync(BusRemoteSession.Core, "session.open", HubPayload.Json(new
            {
                name = _context.Manifest.Name,
                clientId,
                clientSecret = config.Get("clientSecret", string.Empty),
                redirectUri = redirect,
                scopes = parsed.Scopes,
            }));
            var state = (await _context.Bus.CallAsync(BusRemoteSession.Core, "session.state", HubPayload.Json(new { }))).AsJson<CoreSession>();
            if (state is not null) await _voice.OnSessionAsync(state);
        }
        catch (HubCallException ex)
        {
            _voice.Reset(ex.Message);
        }
        finally
        {
            _open.Release();
        }
    }

    private async Task Safely(Task work)
    {
        try
        {
            await work;
        }
        catch (Exception ex) when (ex is RemoteException or HubCallException)
        {
            _context.Logger.Warning(ex.Message);
        }
    }

    private async Task<object> RunLinkAsync(LinkRunRequest link) => link.Action switch
    {
        "mute" => await Done(_remote.MuteAsync(LinkState(link))),
        "deafen" => await Done(_remote.DeafenAsync(LinkState(link))),
        "leave" => await _remote.LeaveAsync(),
        "stream-stop" => await _remote.StopStreamAsync(),
        "stream-leave" => await _remote.StopWatchingAsync(),
        _ => throw new HubCallException(StatusCode.NotFound, Loc.T($"Нет действия {link.Action}.", $"No action {link.Action}.")),
    };

    private static async Task<RemoteResult> Done(Task action)
    {
        await action;
        return Result(RemoteOutcome.Done);
    }

    private static T? Parse<T>(HubPayload payload)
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

    private void Handle<T>(string method, Func<HubPayload, Task<T>> action) =>
        _context.Bus.Handle(method, async (request, _) => HubPayload.Json(await Guard(() => action(request.Payload))));

    /// <summary>Отказ Discord становится ошибкой вызова: тот, кто вызвал, поймёт, что делать.</summary>
    private static async Task<T> Guard<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (RemoteException ex)
        {
            throw new HubCallException(StatusCode.FailedPrecondition, ex.Message);
        }
    }
    
    /// <summary>
    /// Окошко с кнопкой авторизации. Показывается один раз, когда ядро сказало, что сохранённого доступа нет, и убирается,
    /// когда авторизация прошла или Discord пропал. Пока ядро пробует сохранённый токен, окошка нет.
    /// </summary>
    private async Task UpdateAuthNoticeAsync(RemoteState state)
    {
        var need = state.NeedsAuthorization && _context.Config.Get("notifyAuth", true);
        if (Interlocked.Exchange(ref _authShown, need ? 1 : 0) == (need ? 1 : 0)) return;

        try
        {
            if (need)
            {
                await _context.Bus.CallAsync("cap:ui.notifications", "notify.show", HubPayload.Json(new
                {
                    key = AuthKey,
                    title = Loc.T("Discord Remote: нужна авторизация", "Discord Remote: authorization needed"),
                    subtitle = Loc.T("Discord подключён, но пульт не может управлять голосом", "Discord is connected, but the remote cannot control voice"),
                    durationSeconds = 30,
                    capture = _context.Config.Get("noticeCapture", "default"),
                    actions = new[]
                    {
                        new { id = "authorize", label = Loc.T("Авторизовать", "Authorize") },
                        new { id = "dismiss", label = Loc.T("Не сейчас", "Not now") },
                    },
                }));
            }
            else
            {
                await _context.Bus.CallAsync("cap:ui.notifications", "notify.hide", HubPayload.Json(new { key = AuthKey }));
            }
        }
        catch (Exception ex) when (ex is HubCallException or TimeoutException or OperationCanceledException)
        {
            // Уведомлений нет: кнопка «Авторизовать» есть и на странице пульта.
        }
    }

    private void OnVoiceChanged()
    {
        var state = _voice.State;
        _ = UpdateAuthNoticeAsync(state);
        PushState(state);
        _ = _context.Bus.PublishAsync(StateTopic, HubPayload.Json(state));
    }

    private void PushState(RemoteState state)
    {
        var ui = _context.Ui;
        ui.SetStatus("status",
            state.Authorized ? UiLevel.Ok : state.NeedsAuthorization ? UiLevel.Warning : state.Connected ? UiLevel.Busy : UiLevel.Off,
            state.Status.Length > 0 ? state.Status : Loc.T("Нет связи с Discord", "No connection to Discord"), state.User ?? string.Empty);
        ui.Set("canAuthorize", state.Authorized ? "false" : "true");

        var ping = state.PingMs is { } last
            ? Loc.T($"пинг {last:0} мс, в среднем {state.AveragePingMs ?? last:0} мс", $"ping {last:0} ms, {state.AveragePingMs ?? last:0} ms on average")
            : string.Empty;
        if (state.Channel is { } channel) ui.SetStatus("channel", UiLevel.Ok, channel.GuildName is null ? channel.Name : $"{channel.GuildName} / {channel.Name}", ping);
        else ui.SetStatus("channel", UiLevel.Off, Loc.T("Не в канале", "Not in a channel"));
        ui.Set("inChannel", state.Channel is null ? "false" : "true");

        ui.SetStatus("stream", state.Streaming == true ? UiLevel.Ok : UiLevel.Off, state.Streaming switch
        {
            true => Loc.T("Твоя демка идёт", "Your stream is live"),
            false => Loc.T("Демки нет", "You are not streaming"),
            null => Loc.T("Демка: Discord ещё не сообщал", "Stream: Discord has not said yet"),
        });
        ui.SetStatus("voice", !state.Authorized ? UiLevel.Off : state.Muted || state.Deafened ? UiLevel.Warning : UiLevel.Ok,
            state.Muted ? Loc.T("Микрофон выключен", "Mic off") : Loc.T("Микрофон включён", "Mic on"),
            state.Deafened ? Loc.T("звук выключен", "sound off") : Loc.T("звук включён", "sound on"));
        ui.Set("muteLabel", state.Muted ? Loc.T("Включить микрофон", "Unmute") : Loc.T("Выключить микрофон", "Mute"));
        ui.Set("deafenLabel", state.Deafened ? Loc.T("Включить звук", "Undeafen") : Loc.T("Выключить звук", "Deafen"));

        ui.SetItems("members", (state.Channel?.Members ?? []).Select(member => new UiItem(member.Id, member.Name)
        {
            Icon = member.Deafened ? "E74F" : member.Muted ? "F781" : "E720",
            Detail = member.Deafened ? Loc.T("без звука", "deafened") : member.Muted ? Loc.T("без микрофона", "muted") : null,
            Badge = member.Speaking ? Loc.T("говорит", "speaking") : member.Id == state.UserId ? Loc.T("ты", "you") : null,
        }));
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        yield return Ui.Page("main", "Discord Remote", "E7F4",
            Ui.Status("status",
                Ui.Button("authorize", Loc.T("Авторизовать", "Authorize"), accent: true).Bind("visible", "canAuthorize"),
                Ui.Button("reconnect", Loc.T("Переподключить", "Reconnect"))),
            Ui.Status("voice",
                Ui.Button("mute", string.Empty).Bind("label", "muteLabel"),
                Ui.Button("deafen", string.Empty).Bind("label", "deafenLabel")),
            Ui.Status("channel",
                Ui.Button("leave", Loc.T("Выйти", "Leave")).Bind("visible", "inChannel")),
            Ui.Status("stream",
                Ui.Button("stream-stop", Loc.T("Выключить свою", "Stop yours")),
                Ui.Button("stream-leave", Loc.T("Перестать смотреть", "Stop watching"))),
            Ui.Text(Loc.T("Участники канала", "Channel members"), "subtitle"),
            Ui.Items("members", "members", Loc.T("Ты не в канале", "You are not in a channel")),
            Ui.Text(Loc.T(
                "Кто из участников ведёт демку, Discord сторонним программам не сообщает. Чужую демку можно закрыть только перезаходом в канал: он закрывает и твою.",
                "Discord does not tell other programs who is streaming. Someone else's stream can only be closed by rejoining the channel, which closes yours too."),
                "caption"));
    }

    /// <inheritdoc/>
    public void OnLanguageChanged() => PushState(_voice.State);

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        Task? action = uiEvent.NodeId switch
        {
            "authorize" => _remote.AuthorizeAsync(),
            "reconnect" => _remote.ReconnectAsync(),
            "mute" => _remote.MuteAsync(null),
            "deafen" => _remote.DeafenAsync(null),
            "leave" => _remote.LeaveAsync(),
            "stream-stop" => _remote.StopStreamAsync(),
            "stream-leave" => _remote.StopWatchingAsync(),
            _ => null,
        };
        if (action is not null) _ = ReportAsync(action);
    }

    /// <summary>У кнопки нет вызывающего, поэтому ошибка показывается на странице.</summary>
    private async Task ReportAsync(Task action)
    {
        try
        {
            await action;
        }
        catch (Exception ex) when (ex is RemoteException or HubCallException)
        {
            _context.Ui.SetStatus("status", UiLevel.Error, ex.Message);
        }
    }
}
