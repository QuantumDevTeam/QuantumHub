using System.Text.Json;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.MobileDiscord;

/// <summary>Плитка пульта. Формат общий для всех пультов qh.mobile.</summary>
/// <param name="Id">Что придёт в panel.press. Пусто — плитка только показывает.</param>
/// <param name="Caption">Мелкая подпись сверху.</param>
/// <param name="Value">Крупное значение.</param>
/// <param name="Detail">Ещё строки мелко, через перевод строки.</param>
/// <param name="Tone">normal, accent (включено) или danger (выключено то, что обычно включено).</param>
/// <param name="Enabled">Можно ли нажать.</param>
/// <param name="Size">half — половина ширины, full — вся.</param>
public sealed record PanelTile(string Id, string Caption, string Value, string? Detail = null, string Tone = "normal", bool Enabled = true, string Size = "half");

/// <summary>Пульт целиком: ответ panel.get.</summary>
/// <param name="Title">Заголовок.</param>
/// <param name="Tiles">Плитки по порядку.</param>
public sealed record PanelModel(string Title, IReadOnlyList<PanelTile> Tiles);

/// <summary>
/// Пульт Discord на телефоне: то же, что вкладка Discord в панели SteamVR. Апп для двух плагинов сразу: состояние и
/// команды берёт у <c>discord.remote</c>, а показывает через пульты <c>mobile.link</c>. Сам с Discord не говорит.
/// </summary>
[HubPlugin]
public sealed class MobileDiscordPlugin : IHubPlugin, IDependencyAware
{
    private const string Remote = "cap:discord.remote";
    private const string Link = "cap:mobile.link";
    private const string PanelId = "discord";

    private IPluginContext _context = null!;

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        context.Bus.Handle("panel.get", async (_, t) => HubPayload.Json(await BuildAsync(t)));
        context.Bus.Handle("panel.press", async (request, t) =>
        {
            var press = request.Payload.AsJson<JsonElement>();
            var tile = press.TryGetProperty("tile", out var value) ? value.GetString() : null;
            return HubPayload.Json(new { message = await PressAsync(tile, t) });
        });

        // Discord поменялся — телефон перерисует пульт, если он открыт.
        await context.Bus.SubscribeAsync("discord.remote.changed", e =>
        {
            _ = context.Bus.PublishAsync("mobile.panel.changed", HubPayload.Json(new { id = PanelId }));
        }, token);
        await RegisterAsync(token);
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken token) => Task.CompletedTask;

    /// <summary>Ядро телефона перезапустилось и забыло пульты: регистрируемся снова.</summary>
    public async Task OnDependencyRestartedAsync(string providerId, CancellationToken token)
    {
        if (providerId == "qh.mobile") await RegisterAsync(token);
    }

    private async Task RegisterAsync(CancellationToken token)
    {
        try
        {
            await _context.Bus.CallAsync(Link, "panels.register",
                HubPayload.Json(new { id = PanelId, title = "Discord", icon = "", order = 10 }), token: token);
        }
        catch (HubCallException ex)
        {
            _context.Logger.Warning(ex.Message);
        }
    }

    private async Task<PanelModel> BuildAsync(CancellationToken token)
    {
        JsonElement state;
        try
        {
            state = (await _context.Bus.CallAsync(Remote, "remote.state", timeout: TimeSpan.FromSeconds(5), token: token)).AsJson<JsonElement>();
        }
        catch (HubCallException ex)
        {
            return new PanelModel("Discord", [new PanelTile(string.Empty, "Discord", Loc.T("Пульт недоступен", "Remote unavailable"), ex.Message, "danger", false, "full")]);
        }

        var connected = Bool(state, "connected");
        var authorized = Bool(state, "authorized");
        var tiles = new List<PanelTile>();

        if (!connected)
        {
            tiles.Add(new PanelTile("reconnect", "Discord", Loc.T("Не запущен", "Not running"),
                Loc.T("Запусти Discord на ПК. Нажми, чтобы переподключиться.", "Start Discord on the PC. Tap to reconnect."), "danger", true, "full"));
            return new PanelModel("Discord", tiles);
        }
        if (!authorized)
        {
            tiles.Add(new PanelTile("authorize", "Discord", Loc.T("Нужна авторизация", "Authorization needed"),
                Loc.T("Нажми: окно разрешения откроется в Discord на ПК.", "Tap: the permission window opens in Discord on the PC."), "accent", true, "full"));
            return new PanelModel("Discord", tiles);
        }

        var ping = state.TryGetProperty("pingMs", out var p) && p.ValueKind == JsonValueKind.Number ? $" · {p.GetInt32()} ms" : string.Empty;
        tiles.Add(new PanelTile(string.Empty, Loc.T("Пользователь", "User"), Str(state, "user") ?? "Discord", Str(state, "status") + ping, Size: "full"));

        var muted = Bool(state, "muted");
        var deafened = Bool(state, "deafened");
        tiles.Add(new PanelTile("mute", Loc.T("Микрофон", "Microphone"), muted ? Loc.T("Выключен", "Muted") : Loc.T("Включён", "On"), Tone: muted ? "danger" : "accent"));
        tiles.Add(new PanelTile("deafen", Loc.T("Звук", "Sound"), deafened ? Loc.T("Выключен", "Deafened") : Loc.T("Включён", "On"), Tone: deafened ? "danger" : "accent"));

        var inChannel = state.TryGetProperty("channel", out var channel) && channel.ValueKind == JsonValueKind.Object;
        if (inChannel)
        {
            var members = channel.TryGetProperty("members", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(Member).ToList()
                : [];
            var where = Str(channel, "guildName") is { Length: > 0 } guild ? guild + Environment.NewLine : string.Empty;
            tiles.Add(new PanelTile(string.Empty, Loc.T($"Канал · {members.Count}", $"Channel · {members.Count}"), Str(channel, "name") ?? "—",
                where + string.Join(Environment.NewLine, members), Size: "full"));

            var streaming = state.TryGetProperty("streaming", out var s) && s.ValueKind is JsonValueKind.True or JsonValueKind.False ? s.GetBoolean() : (bool?)null;
            tiles.Add(new PanelTile("stream.stop", Loc.T("Моя демка", "My stream"),
                streaming switch { true => Loc.T("Выключить", "Stop"), false => Loc.T("Не идёт", "Off"), null => Loc.T("Выключить", "Stop") },
                streaming is null ? Loc.T("Discord не сказал, идёт ли она", "Discord did not say whether it runs") : null,
                streaming == true ? "accent" : "normal", streaming != false));
            tiles.Add(new PanelTile("stream.leave", Loc.T("Чужая демка", "Someone's stream"), Loc.T("Не смотреть", "Stop watching"),
                Loc.T("Перезайдёт в канал", "Rejoins the channel")));
            tiles.Add(new PanelTile("leave", Loc.T("Голосовой канал", "Voice channel"), Loc.T("Выйти", "Leave"), Tone: "danger", Size: "full"));
        }
        else
        {
            tiles.Add(new PanelTile(string.Empty, Loc.T("Канал", "Channel"), Loc.T("Не в голосовом канале", "Not in a voice channel"), Size: "full"));
        }

        return new PanelModel("Discord", tiles);
    }

    private static string Member(JsonElement member)
    {
        var name = Str(member, "name") ?? "?";
        var marks = (Bool(member, "speaking") ? "🔊 " : "") + (Bool(member, "deafened") ? "🔇 " : Bool(member, "muted") ? "🎙̸ " : "");
        return (marks + name).Trim();
    }

    private async Task<string?> PressAsync(string? tile, CancellationToken token)
    {
        var (method, body) = tile switch
        {
            "mute" => ("voice.mute", (object?)new { }),
            "deafen" => ("voice.deafen", new { }),
            "leave" => ("channel.leave", null),
            "stream.stop" => ("stream.stop", null),
            "stream.leave" => ("stream.leave", null),
            "authorize" => ("authorize", null),
            "reconnect" => ("reconnect", null),
            _ => (null, null),
        };
        if (method is null) return null;

        try
        {
            var reply = await _context.Bus.CallAsync(Remote, method, body is null ? HubPayload.Empty : HubPayload.Json(body), TimeSpan.FromSeconds(10), token);
            var outcome = reply.IsEmpty ? null : reply.AsJson<JsonElement>().TryGetProperty("outcome", out var o) ? o.GetString() : null;
            await _context.Bus.PublishAsync("mobile.panel.changed", HubPayload.Json(new { id = PanelId }), token);
            return outcome switch
            {
                "nothing" => Loc.T("Делать было нечего", "Nothing to do"),
                "rejoined" => Loc.T("Перезашёл в канал", "Rejoined the channel"),
                _ => null,
            };
        }
        catch (HubCallException ex)
        {
            return ex.Message;
        }
    }

    private static bool Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
