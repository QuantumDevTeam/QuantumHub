using System.Text.Json.Nodes;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.DiscordRemote;

/// <summary>Пульт не смог выполнить действие. Текст для человека.</summary>
/// <param name="message">Описание.</param>
public sealed class RemoteException(string message) : Exception(message);

/// <summary>Состояние сессии в ядре Discord, как его отдаёт session.state и событие discord.ipc.state.</summary>
/// <param name="Connected">Есть ли соединение.</param>
/// <param name="Authorized">Прошла ли авторизация.</param>
/// <param name="User">Имя пользователя.</param>
/// <param name="UserId">Его id.</param>
/// <param name="Status">Что происходит, для человека.</param>
/// <param name="NeedsAuthorization">Сохранённого доступа нет или он устарел: нужна авторизация.</param>
public sealed record CoreSession(bool Connected, bool Authorized, string? User, string? UserId, string? Status, bool NeedsAuthorization = false);

/// <summary>Сессия пульта в ядре Discord. Отделена, чтобы логику пульта можно было проверить без хаба.</summary>
public interface IRemoteSession
{
    /// <summary>Команда Discord RPC.</summary>
    /// <param name="command">Имя команды.</param>
    /// <param name="arguments">Аргументы.</param>
    /// <returns>Поле data ответа.</returns>
    /// <exception cref="RemoteException">Discord отказал.</exception>
    Task<JsonNode?> CommandAsync(string command, JsonObject? arguments = null);

    /// <summary>Подписка на событие. Ядро помнит её и повторяет после переподключения.</summary>
    /// <param name="eventName">Событие.</param>
    /// <param name="arguments">Аргументы.</param>
    Task SubscribeAsync(string eventName, JsonObject? arguments = null);

    /// <summary>Отписка.</summary>
    /// <param name="eventName">Событие.</param>
    /// <param name="arguments">Те же аргументы, что при подписке.</param>
    Task UnsubscribeAsync(string eventName, JsonObject? arguments = null);

    /// <summary>Показывает окно разрешения в Discord.</summary>
    Task AuthorizeAsync();

    /// <summary>Переподключается.</summary>
    Task ReconnectAsync();
}

/// <summary>Сессия через возможность discord.ipc ядра Discord.</summary>
/// <param name="bus">Шина.</param>
public sealed class BusRemoteSession(IHubBus bus) : IRemoteSession
{
    /// <summary>Адрес ядра.</summary>
    public const string Core = "cap:discord.ipc";

    /// <summary>AUTHORIZE ждёт, пока человек нажмёт кнопку в Discord.</summary>
    private static readonly TimeSpan AuthorizeTimeout = TimeSpan.FromMinutes(4);

    /// <inheritdoc/>
    public async Task<JsonNode?> CommandAsync(string command, JsonObject? arguments = null)
    {
        var response = await CallAsync("session.command", new JsonObject { ["cmd"] = command, ["args"] = arguments });
        return response.IsEmpty ? null : JsonNode.Parse(response.Data.Span);
    }

    /// <inheritdoc/>
    public Task SubscribeAsync(string eventName, JsonObject? arguments = null) =>
        CallAsync("session.subscribe", new JsonObject { ["evt"] = eventName, ["args"] = arguments });

    /// <inheritdoc/>
    public Task UnsubscribeAsync(string eventName, JsonObject? arguments = null) =>
        CallAsync("session.unsubscribe", new JsonObject { ["evt"] = eventName, ["args"] = arguments });

    /// <inheritdoc/>
    public Task AuthorizeAsync() => CallAsync("session.authorize", [], AuthorizeTimeout);

    /// <inheritdoc/>
    public Task ReconnectAsync() => CallAsync("session.reconnect", []);

    private async Task<HubPayload> CallAsync(string method, JsonObject request, TimeSpan? timeout = null)
    {
        try
        {
            return await bus.CallAsync(Core, method, HubPayload.Json(request), timeout);
        }
        catch (HubCallException ex) when (ex.Status is StatusCode.FailedPrecondition or StatusCode.InvalidArgument or StatusCode.NotFound or StatusCode.Timeout or StatusCode.Unavailable)
        {
            throw new RemoteException(ex.Status == StatusCode.NotFound ? Loc.T("Сессии ещё нет: укажи Client ID в настройках.", "There is no session yet: set the Client ID in the settings.") : ex.Message);
        }
    }
}
