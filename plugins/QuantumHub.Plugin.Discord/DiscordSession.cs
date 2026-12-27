using System.Text.Json;
using System.Text.Json.Nodes;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Discord;

/// <summary>С каким приложением Discord подключается апп.</summary>
/// <param name="ClientId">Client ID.</param>
/// <param name="ClientSecret">Client Secret. Нужен только для авторизации.</param>
/// <param name="RedirectUri">Redirect URI из настроек OAuth2 приложения.</param>
/// <param name="Scopes">Разрешения для авторизации.</param>
public sealed record SessionOptions(string ClientId, string ClientSecret, string RedirectUri, IReadOnlyList<string> Scopes);

/// <summary>Состояние сессии. Ответ session.state и тело события discord.ipc.state.</summary>
/// <param name="Connected">Есть ли соединение с Discord.</param>
/// <param name="Authorized">Прошла ли авторизация: без неё доступны только команды вроде SET_ACTIVITY.</param>
/// <param name="User">Имя пользователя Discord.</param>
/// <param name="UserId">Его id.</param>
/// <param name="Status">Что сейчас происходит, для показа человеку.</param>
/// <param name="NeedsAuthorization">
/// Discord подключён, сохранённого доступа нет или он устарел: без <see cref="DiscordSession.AuthorizeAsync"/> дальше никак.
/// Пока ядро пробует сохранённый токен, флаг не стоит, чтобы апп не дёргал человека зря.
/// </param>
public sealed record SessionState(bool Connected = false, bool Authorized = false, string? User = null, string? UserId = null, string Status = "",
    bool NeedsAuthorization = false);

/// <summary>
/// Одна сессия IPC с Discord от имени одного аппа: рукопожатие с его Client ID, авторизация, команды и события.
/// Что значат команды, сессия не знает. Подписки она запоминает и повторяет после каждого переподключения, поэтому апп
/// подписывается один раз. Окно разрешения в Discord появляется только по прямой команде <see cref="AuthorizeAsync"/>:
/// неожиданный диалог посреди игры никому не нужен.
/// </summary>
/// <param name="connector">Подключение к Discord.</param>
/// <param name="tokens">Обмен токенов.</param>
/// <param name="store">Хранилище токенов этого аппа.</param>
/// <param name="options">Текущие настройки аппа.</param>
/// <param name="enabled">Можно ли сейчас подключаться: апп не выключен и автоподключение включено.</param>
/// <param name="delay">Пауза. Подменяется в тестах.</param>
/// <param name="log">Куда писать смену статуса.</param>
public sealed class DiscordSession(
    IDiscordConnector connector,
    ITokenService tokens,
    ITokenStore store,
    Func<SessionOptions> options,
    Func<bool> enabled,
    Func<TimeSpan, CancellationToken, Task> delay,
    Action<string> log)
{
    /// <summary>Код Discord для недействительного токена.</summary>
    private const int InvalidToken = 4009;
    /// <summary>Ответы сайта Discord, после которых токен обновления больше не годится.</summary>
    private const int BadRequest = 400, Unauthorized = 401;

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    /// <summary>Пользователю нужно время, чтобы прочитать окно в Discord и нажать кнопку.</summary>
    private static readonly TimeSpan AuthorizeTimeout = TimeSpan.FromMinutes(3);

    // #<UNRV>
    /// <summary>Discord отвечает на первую команду долго, пока сам ещё запускается. Рвать из-за этого связь нельзя: всё началось бы заново.</summary>
    private static readonly TimeSpan AuthenticateTimeout = TimeSpan.FromMinutes(1);

    private sealed record Subscription(string Event, JsonObject? Arguments);

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly Dictionary<string, Subscription> _subscriptions = [];
    private volatile DiscordRpcClient? _rpc;
    private SessionState _state = new();

    /// <summary>Текущее состояние.</summary>
    public SessionState State
    {
        get
        {
            lock (_gate) return _state;
        }
    }

    /// <summary>Состояние изменилось.</summary>
    public event Action? StateChanged;

    /// <summary>Событие Discord как есть: имя и данные. Приходит на потоке чтения, долго работать в нём нельзя.</summary>
    public event Action<string, JsonNode?>? Event;

    /// <summary>Рвёт соединение, чтобы подключиться заново с текущими настройками.</summary>
    public async Task ReconnectAsync()
    {
        if (_rpc is { } rpc) await rpc.DisposeAsync();
        lock (_gate)
        {
            if (_wake.CurrentCount == 0) _wake.Release();
        }
    }

    /// <summary>Держит соединение, пока не отменён <paramref name="token"/>.</summary>
    /// <param name="token">Отмена.</param>
    public async Task RunAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!enabled())
                {
                    Update(_ => new SessionState(Status: Loc.T("Выключено", "Off")));
                    await _wake.WaitAsync(token);
                    continue;
                }

                await SessionAsync(options(), token);
                await Task.WhenAny(delay(RetryDelay, token), _wake.WaitAsync(token));
                token.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException)
        {
            // Апп закрыт или плагин останавливается.
        }

        if (_rpc is { } rpc) await rpc.DisposeAsync();
    }

    private async Task SessionAsync(SessionOptions settings, CancellationToken token)
    {
        Stream? stream;
        try
        {
            stream = await connector.ConnectAsync(token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            stream = null;
            log(ex.Message);
        }

        if (stream is null)
        {
            Update(_ => new SessionState(Status: Loc.T("Discord не запущен", "Discord is not running")));
            return;
        }

        var rpc = new DiscordRpcClient(stream);
        rpc.EventReceived += OnEvent;
        try
        {
            var ready = await rpc.ConnectAsync(settings.ClientId, token);
            _rpc = rpc;
            var user = ready["user"];
            Update(_ => new SessionState(true, User: user?["username"]?.GetValue<string>(), UserId: user?["id"]?.GetValue<string>(),
                Status: Loc.T("Подключено", "Connected")));

            await TryRestoreAuthorizationAsync(rpc, settings, token);
            Update(state => state.Authorized || state.NeedsAuthorization
                ? state
                : state with { NeedsAuthorization = true, Status = Loc.T("Подключено. Нужна авторизация", "Connected. Authorization is needed") });
            await rpc.Closed.WaitAsync(token);
            Update(_ => new SessionState(Status: Loc.T("Соединение с Discord потеряно", "Lost connection to Discord")));
        }
        catch (Exception ex) when (ex is DiscordRpcException or TimeoutException)
        {
            Update(_ => new SessionState(Status: ex is TimeoutException ? Loc.T("Discord не ответил вовремя", "Discord did not answer in time") : ex.Message));
        }
        finally
        {
            _rpc = null;
            await rpc.DisposeAsync();
        }
    }

    // #<UNRV>
    private async Task TryRestoreAuthorizationAsync(DiscordRpcClient rpc, SessionOptions settings, CancellationToken token)
    {
        if (store.Load() is not { } saved) return;

        try
        {
            await AuthenticateAsync(rpc, saved.Access, token);
        }
        catch (DiscordRpcException ex) when (ex.Code == InvalidToken && saved.Refresh is not null)
        {
            try
            {
                var fresh = await tokens.RefreshAsync(saved.Refresh, settings, token);
                store.Save(fresh);
                await AuthenticateAsync(rpc, fresh.Access, token);
            }
            catch (DiscordRpcException refused) when (refused.Code is BadRequest or Unauthorized)
            {
                Expired(refused.Message);
            }
            catch (Exception failure) when (failure is HttpRequestException or JsonException or DiscordRpcException || failure is OperationCanceledException && !token.IsCancellationRequested)
            {
                // Нет сети или сайт Discord не отвечает. Вход при этом цел: пробуем снова со следующим подключением.
                log(failure.Message);
                throw new DiscordRpcException(0, Loc.T("Нет связи с сайтом Discord, вход продлится позже", "The Discord website is unreachable, the sign-in is renewed later"));
            }
        }
        catch (DiscordRpcException ex) when (ex.Code == InvalidToken)
        {
            Expired(ex.Message);
        }
        catch (DiscordRpcException ex)
        {
            // Токен тут, похоже, ни при чём, поэтому он остаётся до следующего подключения.
            Update(state => state with { NeedsAuthorization = true, Status = ex.Message });
        }
    }

    private void Expired(string reason)
    {
        log(reason);
        store.Save(null);
        Update(state => state with { NeedsAuthorization = true, Status = Loc.T("Авторизация устарела, авторизуйся заново", "Authorization expired, authorize again") });
    }

    /// <summary>Показывает окно разрешения в Discord и получает доступ ко всему, что разрешено scope аппа.</summary>
    /// <param name="token">Отмена.</param>
    /// <exception cref="DiscordRpcException">Пользователь отказал или настройки неверны.</exception>
    public async Task AuthorizeAsync(CancellationToken token = default)
    {
        var rpc = Connection();
        var settings = options();
        if (string.IsNullOrWhiteSpace(settings.ClientSecret))
            throw new DiscordRpcException(0, Loc.T("Для авторизации нужен Client Secret аппа.", "Authorization needs the Client Secret of the app."));

        Update(state => state with { Status = Loc.T("Подтверди доступ в окне Discord", "Confirm access in the Discord window") });
        JsonNode? response;
        try
        {
            response = await rpc.CommandAsync("AUTHORIZE",
                new JsonObject { ["client_id"] = settings.ClientId, ["scopes"] = new JsonArray(settings.Scopes.Select(scope => (JsonNode?)scope).ToArray()) },
                timeout: AuthorizeTimeout, token: token);
        }
        catch (DiscordRpcException ex)
        {
            Update(state => state with { Status = ex.Message });
            throw;
        }

        var code = response?["code"]?.GetValue<string>() ?? throw new DiscordRpcException(0, Loc.T("Discord не вернул код.", "Discord returned no code."));
        var issued = await tokens.ExchangeAsync(code, settings, token);
        store.Save(issued);
        await AuthenticateAsync(rpc, issued.Access, token);
    }

    private async Task AuthenticateAsync(DiscordRpcClient rpc, string accessToken, CancellationToken token)
    {
        await rpc.CommandAsync("AUTHENTICATE", new JsonObject { ["access_token"] = accessToken }, timeout: AuthenticateTimeout, token: token);
        Update(state => state with { Authorized = true, NeedsAuthorization = false, Status = Loc.T("Подключено", "Connected") });

        List<Subscription> remembered;
        lock (_gate) remembered = [.. _subscriptions.Values];
        foreach (var subscription in remembered) await TrySubscribeAsync(rpc, subscription);
    }

    /// <summary>Подписки без нужного scope не проходят. Это не повод рвать сессию: остальное работает.</summary>
    private async Task TrySubscribeAsync(DiscordRpcClient rpc, Subscription subscription)
    {
        try
        {
            await rpc.CommandAsync("SUBSCRIBE", subscription.Arguments?.DeepClone().AsObject(), subscription.Event);
        }
        catch (DiscordRpcException ex)
        {
            log(Loc.T($"Discord не дал подписаться на {subscription.Event}: {ex.Message}", $"Discord refused the subscription to {subscription.Event}: {ex.Message}"));
        }
    }

    private DiscordRpcClient Connection() => _rpc ?? throw new DiscordRpcException(0, Loc.T("Нет связи с Discord.", "No connection to Discord."));

    /// <summary>Выполняет любую команду Discord RPC.</summary>
    /// <param name="command">Имя команды.</param>
    /// <param name="arguments">Аргументы.</param>
    /// <param name="eventName">Имя события для SUBSCRIBE и UNSUBSCRIBE.</param>
    /// <returns>Поле data ответа.</returns>
    public Task<JsonNode?> CommandAsync(string command, JsonObject? arguments = null, string? eventName = null) =>
        Connection().CommandAsync(command, arguments, eventName);

    /// <summary>
    /// Подписывается на событие и запоминает подписку: после переподключения и авторизации она восстановится сама.
    /// Если авторизации ещё нет, подписка просто ждёт её.
    /// </summary>
    /// <param name="eventName">Имя события.</param>
    /// <param name="arguments">Аргументы, например channel_id.</param>
    /// <exception cref="DiscordRpcException">Discord отказал: подписка не запоминается.</exception>
    public async Task SubscribeAsync(string eventName, JsonObject? arguments = null)
    {
        var subscription = new Subscription(eventName, arguments?.DeepClone().AsObject());
        var key = Key(eventName, arguments);
        lock (_gate) _subscriptions[key] = subscription;

        if (_rpc is not { } rpc || !State.Authorized) return;
        try
        {
            await rpc.CommandAsync("SUBSCRIBE", subscription.Arguments?.DeepClone().AsObject(), eventName);
        }
        catch (DiscordRpcException)
        {
            lock (_gate) _subscriptions.Remove(key);
            throw;
        }
    }

    /// <summary>Отписывается и забывает подписку.</summary>
    /// <param name="eventName">Имя события.</param>
    /// <param name="arguments">Те же аргументы, что при подписке.</param>
    public async Task UnsubscribeAsync(string eventName, JsonObject? arguments = null)
    {
        bool known;
        lock (_gate) known = _subscriptions.Remove(Key(eventName, arguments));
        if (!known || _rpc is not { } rpc || !State.Authorized) return;

        try
        {
            await rpc.CommandAsync("UNSUBSCRIBE", arguments?.DeepClone().AsObject(), eventName);
        }
        catch (DiscordRpcException)
        {
            // Discord уже не шлёт это событие: забыть подписку достаточно.
        }
    }

    private static string Key(string eventName, JsonObject? arguments) => $"{eventName} {arguments?.ToJsonString()}";

    private void OnEvent(string name, JsonNode? data) => Event?.Invoke(name, data);

    private void Update(Func<SessionState, SessionState> change)
    {
        SessionState next;
        string? status = null;
        lock (_gate)
        {
            next = change(_state);
            if (next == _state) return;
            if (next.Status != _state.Status) status = next.Status;
            _state = next;
        }

        if (status is { Length: > 0 }) log(status);
        StateChanged?.Invoke();
    }
}
