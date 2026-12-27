// #<UNRV>
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Google.Protobuf;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;
using QuantumHub.ProtoMemProtocol;

namespace QuantumHub.Cli;

/// <summary>Команды для нейронок и скриптов: что умеют плагины, вызов с полями и ожидание событий.</summary>
/// <param name="output">Куда писать результат.</param>
/// <param name="error">Куда писать ошибки.</param>
/// <param name="json">Выводить ли JSON.</param>
internal sealed class ToolCommands(TextWriter output, TextWriter error, bool json)
{
    /// <summary>Начало адреса, когда зовут не плагин, а возможность.</summary>
    private const string CapabilityPrefix = "cap:";

    /// <summary>Показывает методы и события плагинов, которые сейчас можно звать.</summary>
    /// <param name="client">Клиент хаба.</param>
    /// <param name="filter">Id, имя или их часть. Пусто значит все.</param>
    public async Task<int> ListAsync(HubClient client, string? filter)
    {
        var plugins = (await PluginsAsync(client)).Where(plugin => plugin.Manifest.Tools.Count + plugin.Manifest.Events.Count > 0 && Usable(plugin) && Fits(plugin.Manifest, filter)).ToList();
        if (json)
        {
            var array = new JsonArray([.. plugins.Select(plugin => new JsonObject
            {
                ["plugin"] = plugin.Manifest.Id,
                ["name"] = plugin.Manifest.Name,
                ["tools"] = ToArray(plugin.Manifest.Tools),
                ["events"] = ToArray(plugin.Manifest.Events),
            })]);
            await output.WriteLineAsync(array.ToJsonString(HubPayload.JsonOptions));
            return CliApp.Ok;
        }

        if (plugins.Count == 0)
        {
            await error.WriteLineAsync(Loc.T("Ничего не нашлось: таких плагинов нет, они выключены или не описали свои методы.", "Nothing found: no such plugins, they are off or do not describe their methods."));
            return CliApp.Failed;
        }

        foreach (var plugin in plugins) await output.WriteLineAsync(Describe(plugin.Manifest));
        return CliApp.Ok;
    }

    /// <summary>Собирает тело запроса из полей. Если метод описан, тип поля берётся из описания: строка "123" останется строкой.</summary>
    /// <param name="client">Клиент хаба.</param>
    /// <param name="target">Адрес: id плагина или "cap:возможность".</param>
    /// <param name="method">Метод.</param>
    /// <param name="fields">Поля вида "имя=значение".</param>
    public static async Task<HubPayload> BodyAsync(HubClient client, string target, string method, IEnumerable<string> fields)
    {
        var tool = (await PluginsAsync(client)).Select(plugin => plugin.Manifest)
            .Where(manifest => manifest.Id == target || manifest.Provides.Any(capability => CapabilityPrefix + capability.Name == target))
            .SelectMany(manifest => manifest.Tools).FirstOrDefault(tool => tool.Method == method);
        return HubPayload.Json(Body(tool, fields));
    }

    /// <summary>Собирает JSON из полей.</summary>
    /// <param name="tool">Описание метода, если оно есть.</param>
    /// <param name="fields">Поля вида "имя=значение".</param>
    public static JsonObject Body(Tool? tool, IEnumerable<string> fields)
    {
        var body = new JsonObject();
        foreach (var field in fields)
        {
            var split = field.IndexOf('=');
            var (name, value) = (field[..split], field[(split + 1)..]);
            var isText = tool?.Parameters.FirstOrDefault(parameter => parameter.Name == name)?.Type == "string";
            body[name] = isText || !CliApp.IsJson(value) ? value : JsonNode.Parse(value);
        }

        return body;
    }

    /// <summary>Ждёт событий и пишет каждое своей строкой.</summary>
    /// <param name="client">Клиент хаба.</param>
    /// <param name="topics">Топики.</param>
    /// <param name="count">После скольких событий выйти. Ноль — не выходить.</param>
    /// <param name="timeout">Сколько ждать всего.</param>
    /// <param name="token">Отмена по Ctrl+C.</param>
    /// <returns>Успех, если пришли все нужные события.</returns>
    public async Task<int> WatchAsync(HubClient client, IReadOnlyList<string> topics, int count, TimeSpan? timeout, CancellationToken token)
    {
        var gate = new Lock();
        var seen = 0;
        var result = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Disconnected += () => result.TrySetResult(CliApp.NoHub);

        var subscriptions = new List<IDisposable>();
        try
        {
            foreach (var topic in topics)
            {
                subscriptions.Add(await client.SubscribeAsync(topic, e =>
                {
                    lock (gate)
                    {
                        if (count > 0 && seen >= count) return;
                        output.WriteLine(Format(e));
                        output.Flush();
                        if (++seen == count) result.TrySetResult(CliApp.Ok);
                    }
                }, token));
            }

            return await (timeout is { } limit ? result.Task.WaitAsync(limit, token) : result.Task.WaitAsync(token));
        }
        catch (TimeoutException)
        {
            // Без -n просили просто послушать какое-то время, и это удалось.
            if (count == 0) return CliApp.Ok;
            await error.WriteLineAsync(Loc.T($"Время вышло, событий: {seen} из {count}.", $"Timed out, events: {seen} of {count}."));
            return CliApp.Failed;
        }
        finally
        {
            foreach (var subscription in subscriptions) subscription.Dispose();
        }
    }

    /// <summary>Описание плагина текстом: его читают и люди, и нейронки, поэтому оно короткое.</summary>
    /// <param name="manifest">Манифест.</param>
    public static string Describe(PluginManifest manifest)
    {
        var text = new StringBuilder($"{manifest.Id}  {manifest.Name}\n");
        foreach (var tool in manifest.Tools)
        {
            var body = tool.Text.Length > 0 ? " <text>" : string.Concat(tool.Parameters.Select(parameter => parameter.Required ? $" {parameter.Name}" : $" [{parameter.Name}]"));
            text.Append($"  {tool.Method}{body}{(tool.Ask ? "  (ASK FIRST)" : string.Empty)}\n      {tool.Description}\n");
            if (tool.Text.Length > 0) text.Append($"      text: {tool.Text}\n");
            foreach (var parameter in tool.Parameters)
                text.Append($"      {parameter.Name}: {(parameter.Type.Length > 0 ? parameter.Type : "string")}{(parameter.Description.Length > 0 ? $", {parameter.Description}" : string.Empty)}\n");
            if (tool.Returns.Length > 0) text.Append($"      returns: {tool.Returns}\n");
        }

        foreach (var item in manifest.Events) text.Append($"  event {item.Topic}\n      {item.Description}\n");
        return text.ToString();
    }

    private string Format(HubEvent e)
    {
        var readable = e.Payload.ContentType is HubPayload.JsonType or HubPayload.TextType;
        var data = readable ? e.Payload.AsText() : e.Payload.IsEmpty ? string.Empty : $"<{e.Payload.ContentType}, {e.Payload.Data.Length} bytes>";
        if (!json) return $"{DateTime.Now:HH:mm:ss} {e.Topic} {data}".TrimEnd();

        var body = e.Payload.ContentType == HubPayload.JsonType ? JsonNode.Parse(data) : JsonValue.Create(data);
        return new JsonObject { ["topic"] = e.Topic, ["source"] = e.Source, ["data"] = body }.ToJsonString(HubPayload.JsonOptions);
    }

    /// <summary>Плагин, который запускается по требованию, стоит, но вызов его разбудит.</summary>
    private static bool Usable(PluginInfo plugin) =>
        plugin.State == PluginState.Running || (plugin.State == PluginState.Stopped && plugin.Manifest.Activation == "onDemand");

    private static bool Fits(PluginManifest manifest, string? filter) => string.IsNullOrEmpty(filter)
        || manifest.Id.Contains(filter, StringComparison.OrdinalIgnoreCase) || manifest.Name.Contains(filter, StringComparison.OrdinalIgnoreCase);

    private static JsonArray ToArray(IEnumerable<IMessage> messages) => new([.. messages.Select(message => JsonNode.Parse(JsonFormatter.Default.Format(message)))]);

    private static async Task<IReadOnlyList<PluginInfo>> PluginsAsync(HubClient client) =>
        (await client.CallAsync<PluginList>(Envelopes.HubTarget, "hub.plugins.list", new PluginRef())).Plugins;
}
