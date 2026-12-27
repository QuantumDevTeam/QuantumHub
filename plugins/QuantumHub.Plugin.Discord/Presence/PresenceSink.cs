using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Discord.Presence;

/// <summary>Куда уходит готовый показ. Отделено от конвейера, чтобы тот не знал про соединения и лимиты Discord.</summary>
public interface IPresenceSink : IAsyncDisposable
{
    /// <summary>Приводит Discord к нужному виду. Вызывается часто: если менять нечего, ничего и не отправляется.</summary>
    /// <param name="activities">Активность для каждого Client ID. Тех, кого здесь нет, из Discord надо убрать.</param>
    /// <param name="token">Отмена.</param>
    Task ApplyAsync(IReadOnlyDictionary<string, JsonObject> activities, CancellationToken token);

    /// <summary>Что с соединением для Client ID, для показа человеку.</summary>
    /// <param name="clientId">Client ID.</param>
    string StatusOf(string clientId);
}

/// <summary>
/// Соединения с Discord для аппов. Discord привязывает соединение к одному Client ID, поэтому у каждого аппа своё.
/// Открывается оно, только когда аппу пришла очередь показываться, а закрывается, когда очередь ушла: закрытие само
/// убирает активность из профиля. Одинаковое не отправляется повторно, а обновления одного соединения идут не чаще
/// <see cref="MinUpdateInterval"/>: Discord пропускает около пяти за двадцать секунд.
/// </summary>
/// <param name="connector">Подключение к Discord.</param>
/// <param name="time">Часы.</param>
/// <param name="processId">Процесс, от имени которого показывается активность.</param>
/// <param name="log">Журнал.</param>
public sealed class DiscordPresenceSink(IDiscordConnector connector, TimeProvider time, int processId, Action<string> log) : IPresenceSink
{
    /// <summary>Не чаще одного обновления за это время на соединение.</summary>
    public static readonly TimeSpan MinUpdateInterval = TimeSpan.FromSeconds(4);

    /// <summary>Пауза перед новой попыткой, если Discord не запущен или отказал.</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    private sealed class Link
    {
        public DiscordRpcClient? Rpc;
        public string? Sent;
        public DateTimeOffset LastSent = DateTimeOffset.MinValue;
        public DateTimeOffset RetryAt = DateTimeOffset.MinValue;
    }

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, Link> _links = [];
    private readonly ConcurrentDictionary<string, string> _status = new();

    /// <inheritdoc/>
    public string StatusOf(string clientId) => _status.GetValueOrDefault(clientId) ?? Loc.T("Ждёт очереди", "Waiting for its turn");

    /// <inheritdoc/>
    public async Task ApplyAsync(IReadOnlyDictionary<string, JsonObject> activities, CancellationToken token)
    {
        await _gate.WaitAsync(token);
        try
        {
            foreach (var (clientId, link) in _links.ToList())
            {
                if (activities.ContainsKey(clientId)) continue;
                _links.Remove(clientId);
                _status.TryRemove(clientId, out _);
                await CloseAsync(link);
            }

            foreach (var (clientId, activity) in activities)
            {
                if (!_links.TryGetValue(clientId, out var link)) _links[clientId] = link = new Link();
                await ShowAsync(clientId, link, activity, token);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ShowAsync(string clientId, Link link, JsonObject activity, CancellationToken token)
    {
        var now = time.GetUtcNow();
        if (link.Rpc is { Closed.IsCompleted: true })
        {
            await CloseAsync(link);
            link.RetryAt = now + RetryDelay;
            _status[clientId] = Loc.T("Соединение с Discord потеряно", "Lost connection to Discord");
        }

        if (link.Rpc is null && (now < link.RetryAt || !await ConnectAsync(clientId, link, token))) return;

        var json = activity.ToJsonString();
        if (json == link.Sent || now - link.LastSent < MinUpdateInterval) return;

        link.Sent = json;
        link.LastSent = now;
        try
        {
            await link.Rpc!.CommandAsync("SET_ACTIVITY", new JsonObject { ["pid"] = processId, ["activity"] = activity.DeepClone() }, token: token);
            _status[clientId] = Loc.T("Показывается", "Showing");
        }
        catch (DiscordRpcException ex)
        {
            // Discord отверг саму активность. Повторять её без изменений бесполезно, поэтому она остаётся отправленной.
            _status[clientId] = ex.Message;
            log(Loc.T($"Discord отказал аппу {clientId}: {ex.Message}", $"Discord rejected app {clientId}: {ex.Message}"));
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or ObjectDisposedException)
        {
            await CloseAsync(link);
            link.RetryAt = now + RetryDelay;
            _status[clientId] = Loc.T("Discord не ответил", "Discord did not answer");
        }
    }

    private async Task<bool> ConnectAsync(string clientId, Link link, CancellationToken token)
    {
        Stream? stream;
        try
        {
            stream = await connector.ConnectAsync(token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            stream = null;
        }

        if (stream is null)
        {
            link.RetryAt = time.GetUtcNow() + RetryDelay;
            _status[clientId] = Loc.T("Discord не запущен", "Discord is not running");
            return false;
        }

        var rpc = new DiscordRpcClient(stream);
        try
        {
            await rpc.ConnectAsync(clientId, token);
        }
        catch (Exception ex) when (ex is DiscordRpcException or TimeoutException)
        {
            await rpc.DisposeAsync();
            link.RetryAt = time.GetUtcNow() + RetryDelay;
            _status[clientId] = ex.Message;
            log(Loc.T($"Discord не принял Client ID {clientId}: {ex.Message}", $"Discord refused Client ID {clientId}: {ex.Message}"));
            return false;
        }

        link.Rpc = rpc;
        link.Sent = null;
        link.LastSent = DateTimeOffset.MinValue;
        _status[clientId] = Loc.T("Подключено", "Connected");
        return true;
    }

    private static async Task CloseAsync(Link link)
    {
        if (link.Rpc is not { } rpc) return;
        link.Rpc = null;
        link.Sent = null;
        await rpc.DisposeAsync();
    }

    /// <summary>Закрывает все соединения, и Discord убирает их активности.</summary>
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            foreach (var link in _links.Values) await CloseAsync(link);
            _links.Clear();
            _status.Clear();
        }
        finally
        {
            _gate.Release();
        }
    }
}
