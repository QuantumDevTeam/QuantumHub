using System.Text.Json.Nodes;
using QuantumHub.Contracts.Ui;
using QuantumHub.Plugin.Discord.Presence;

namespace QuantumHub.Plugin.Discord;

/// <summary>Запрос session.open.</summary>
/// <param name="Key">Имя аппа внутри плагина. Пусто значит "main".</param>
/// <param name="Name">Имя для показа в списке аппов.</param>
/// <param name="ClientId">Client ID приложения Discord.</param>
/// <param name="ClientSecret">Client Secret. Нужен только для авторизации и хранится только в памяти.</param>
/// <param name="RedirectUri">Redirect URI из настроек OAuth2 приложения.</param>
/// <param name="Scopes">Разрешения для авторизации.</param>
public sealed record SessionRequest(string? Key, string? Name, string ClientId, string? ClientSecret = null, string? RedirectUri = null, IReadOnlyList<string>? Scopes = null);

/// <summary>Апп с сессией IPC.</summary>
/// <param name="Id">Полный id: плагин и имя аппа через "/".</param>
/// <param name="Owner">Кто открыл сессию. Его заполняет хаб.</param>
/// <param name="Name">Имя для показа.</param>
/// <param name="Options">Настройки приложения Discord.</param>
public sealed record SessionApp(string Id, string Owner, string Name, SessionOptions Options);

/// <summary>Сессия в списке аппов.</summary>
/// <param name="Id">Полный id.</param>
/// <param name="Owner">Кто открыл.</param>
/// <param name="Name">Имя.</param>
/// <param name="ClientId">Client ID.</param>
/// <param name="State">Состояние.</param>
public sealed record SessionView(string Id, string Owner, string Name, string ClientId, SessionState State);

/// <summary>
/// Сессии IPC всех аппов. Каждый апп открывает свою со своим Client ID, а хост держит их соединения, пока апп жив и не
/// выключен. Что апп делает со своей сессией, хост не знает.
/// </summary>
/// <param name="connector">Подключение к Discord.</param>
/// <param name="tokens">Обмен токенов.</param>
/// <param name="storeFor">Хранилище токенов аппа по его id.</param>
/// <param name="enabled">Можно ли подключать апп по его id.</param>
/// <param name="delay">Пауза. Подменяется в тестах.</param>
/// <param name="log">Журнал.</param>
public sealed class SessionHost(
    IDiscordConnector connector,
    ITokenService tokens,
    Func<string, ITokenStore> storeFor,
    Func<string, bool> enabled,
    Func<TimeSpan, CancellationToken, Task> delay,
    Action<string> log)
{
    private sealed class Entry(SessionApp app)
    {
        public SessionApp App = app;
        public DiscordSession Session = null!;
        public CancellationTokenSource Stop = new();
        public Task Loop = Task.CompletedTask;
        public bool Enabled;
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = [];

    /// <summary>Список сессий изменился или у одной из них сменилось состояние.</summary>
    public event Action? Changed;

    /// <summary>Состояние сессии изменилось. Аргумент — id аппа.</summary>
    public event Action<string, SessionState>? StateChanged;

    /// <summary>Событие Discord от сессии аппа: id аппа, имя и данные.</summary>
    public event Action<string, string, JsonNode?>? Event;

    /// <summary>Все сессии.</summary>
    public IReadOnlyList<SessionView> Snapshot()
    {
        lock (_gate)
            return _entries.Values.Select(entry => new SessionView(entry.App.Id, entry.App.Owner, entry.App.Name, entry.App.Options.ClientId, entry.Session.State)).ToList();
    }

    /// <summary>Открывает сессию или меняет её настройки. Новый Client ID переподключает её.</summary>
    /// <param name="owner">Кто открывает.</param>
    /// <param name="request">Запрос.</param>
    /// <returns>Апп.</returns>
    /// <exception cref="ArgumentException">Client ID пуст или не похож на настоящий.</exception>
    public SessionApp Open(string owner, SessionRequest request)
    {
        var clientId = PresenceRegistry.ValidClientId(request.ClientId);
        var id = PresenceApp.MakeId(owner, request.Key);
        var options = new SessionOptions(clientId, request.ClientSecret?.Trim() ?? string.Empty,
            string.IsNullOrWhiteSpace(request.RedirectUri) ? "http://127.0.0.1" : request.RedirectUri.Trim(),
            request.Scopes?.Where(scope => !string.IsNullOrWhiteSpace(scope)).Select(scope => scope.Trim()).Distinct().ToList() ?? ["rpc"]);
        var app = new SessionApp(id, owner, string.IsNullOrWhiteSpace(request.Name) ? id : request.Name.Trim(), options);

        Entry? reconnect = null;
        lock (_gate)
        {
            if (_entries.TryGetValue(id, out var existing))
            {
                if (existing.App.Options.ClientId != clientId) reconnect = existing;
                existing.App = app;
            }
            else
            {
                Start(new Entry(app));
            }
        }

        if (reconnect is not null) _ = reconnect.Session.ReconnectAsync();
        Changed?.Invoke();
        return app;
    }

    private void Start(Entry entry)
    {
        var id = entry.App.Id;
        entry.Enabled = enabled(id);
        entry.Session = new DiscordSession(connector, tokens, storeFor(id), () => entry.App.Options, () => enabled(id), delay,
            message => log($"{entry.App.Name}: {message}"));
        entry.Session.StateChanged += () =>
        {
            StateChanged?.Invoke(id, entry.Session.State);
            Changed?.Invoke();
        };
        entry.Session.Event += (name, data) => Event?.Invoke(id, name, data);
        _entries[id] = entry;
        entry.Loop = Task.Run(() => entry.Session.RunAsync(entry.Stop.Token), CancellationToken.None);
    }

    /// <summary>Сессия аппа.</summary>
    /// <param name="owner">Владелец.</param>
    /// <param name="key">Имя аппа.</param>
    /// <exception cref="KeyNotFoundException">Сессии нет.</exception>
    public DiscordSession Get(string owner, string? key)
    {
        var id = PresenceApp.MakeId(owner, key);
        lock (_gate)
        {
            return _entries.TryGetValue(id, out var entry)
                ? entry.Session
                : throw new KeyNotFoundException(Loc.T($"У аппа {id} нет сессии: сначала вызови session.open.", $"App {id} has no session: call session.open first."));
        }
    }

    /// <summary>Закрывает сессию аппа.</summary>
    /// <param name="owner">Владелец.</param>
    /// <param name="key">Имя аппа.</param>
    public Task CloseAsync(string owner, string? key) => RemoveAsync(entry => entry.App.Id == PresenceApp.MakeId(owner, key));

    /// <summary>Закрывает все сессии владельца.</summary>
    /// <param name="owner">Владелец.</param>
    public Task RemoveOwnerAsync(string owner) => RemoveAsync(entry => entry.App.Owner == owner);

    /// <summary>Закрывает всё. Для остановки плагина.</summary>
    public Task CloseAllAsync() => RemoveAsync(_ => true);

    private async Task RemoveAsync(Func<Entry, bool> match)
    {
        List<Entry> removed;
        lock (_gate)
        {
            removed = _entries.Values.Where(match).ToList();
            foreach (var entry in removed) _entries.Remove(entry.App.Id);
        }

        if (removed.Count == 0) return;
        foreach (var entry in removed)
        {
            await entry.Stop.CancelAsync();
            await entry.Loop;
        }

        Changed?.Invoke();
    }

    /// <summary>Выключатели изменились: переподключает только те сессии, которых это касается.</summary>
    public void Refresh()
    {
        List<Entry> changed;
        lock (_gate)
        {
            changed = _entries.Values.Where(entry => entry.Enabled != enabled(entry.App.Id)).ToList();
            foreach (var entry in changed) entry.Enabled = !entry.Enabled;
        }

        foreach (var entry in changed) _ = entry.Session.ReconnectAsync();
    }
}
