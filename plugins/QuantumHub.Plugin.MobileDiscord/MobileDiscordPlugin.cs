// #<UNRV>
using System.Text.Json;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Mobile;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.MobileDiscord;

/// <summary>
/// Пульт Discord на телефоне: то же, что вкладка Discord в панели SteamVR. Апп для двух плагинов сразу: состояние и
/// команды берёт у <c>discord.remote</c>, а показывает через пульты <c>mobile.link</c>. Сам с Discord не говорит.
/// </summary>
[HubPlugin]
public sealed class MobileDiscordPlugin : PhonePanelPlugin
{
    private const string Remote = "cap:discord.remote";

    /// <inheritdoc/>
    protected override string PanelId => "discord";
    /// <inheritdoc/>
    protected override string Title => "Discord";
    /// <inheritdoc/>
    protected override int Order => 10;
    /// <inheritdoc/>
    protected override IReadOnlyList<string> Topics => ["discord.remote.changed"];

    /// <inheritdoc/>
    protected override async Task<IReadOnlyList<PanelTile>> BuildAsync(CancellationToken token)
    {
        var state = await ReadAsync<JsonElement>(Remote, "remote.state", token);
        var connected = Bool(state, "connected");
        var authorized = Bool(state, "authorized");
        var tiles = new List<PanelTile>();

        if (!connected)
        {
            tiles.Add(new PanelTile("reconnect", "Discord", Loc.T("Не запущен", "Not running"),
                Loc.T("Запусти Discord на ПК. Нажми, чтобы переподключиться.", "Start Discord on the PC. Tap to reconnect."), "danger", true, "full"));
            return tiles;
        }
        if (!authorized)
        {
            tiles.Add(new PanelTile("authorize", "Discord", Loc.T("Нужна авторизация", "Authorization needed"),
                Loc.T("Нажми: окно разрешения откроется в Discord на ПК.", "Tap: the permission window opens in Discord on the PC."), "accent", true, "full"));
            return tiles;
        }

        var ping = state.TryGetProperty("pingMs", out var p) && p.ValueKind == JsonValueKind.Number ? $" · {p.GetInt32()} ms" : string.Empty;
        tiles.Add(new PanelTile(string.Empty, Loc.T("Пользователь", "User"), Str(state, "user") ?? "Discord", Str(state, "status") + ping, Size: "full"));

        var muted = Bool(state, "muted");
        var deafened = Bool(state, "deafened");
        tiles.Add(new PanelTile("mute", Loc.T("Микрофон", "Microphone"), muted ? Loc.T("Выключен", "Muted") : Loc.T("Включён", "On"), Tone: muted ? "danger" : "accent") { Widget = true });
        tiles.Add(new PanelTile("deafen", Loc.T("Звук", "Sound"), deafened ? Loc.T("Выключен", "Deafened") : Loc.T("Включён", "On"), Tone: deafened ? "danger" : "accent") { Widget = true });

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

        return tiles;
    }

    private static string Member(JsonElement member)
    {
        var name = Str(member, "name") ?? "?";
        var marks = (Bool(member, "speaking") ? "🔊 " : "") + (Bool(member, "deafened") ? "🔇 " : Bool(member, "muted") ? "🎙̸ " : "");
        return (marks + name).Trim();
    }

    /// <inheritdoc/>
    protected override async Task<string?> PressAsync(PanelPress press, CancellationToken token)
    {
        var (method, body) = press.Tile switch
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

        var reply = await Context.Bus.CallAsync(Remote, method, body is null ? HubPayload.Empty : HubPayload.Json(body), TimeSpan.FromSeconds(10), token);
        var outcome = reply.IsEmpty ? null : reply.AsJson<JsonElement>().TryGetProperty("outcome", out var o) ? o.GetString() : null;
        PanelChanged();
        return outcome switch
        {
            "nothing" => Loc.T("Делать было нечего", "Nothing to do"),
            "rejoined" => Loc.T("Перезашёл в канал", "Rejoined the channel"),
            _ => null,
        };
    }

    private static bool Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
