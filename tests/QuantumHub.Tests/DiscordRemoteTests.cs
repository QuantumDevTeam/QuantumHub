using System.Text.Json.Nodes;
using QuantumHub.Plugin.DiscordRemote;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Пульт Discord на поддельной сессии: что он знает о голосе, какие команды шлёт и когда отказывается.</summary>
public class DiscordRemoteTests
{
    private const string Me = "42";

    private sealed class FakeSession : IRemoteSession
    {
        public List<(string Command, string Args)> Commands { get; } = [];
        public List<string> Subscriptions { get; } = [];
        public HashSet<string> Refused { get; } = [];
        public bool Muted { get; set; }
        public JsonObject? Channel { get; set; }

        public Task<JsonNode?> CommandAsync(string command, JsonObject? arguments = null)
        {
            if (Refused.Contains(command)) throw new RemoteException("Unknown command");
            Commands.Add((command, arguments?.ToJsonString() ?? "{}"));
            if (command == "SET_VOICE_SETTINGS" && arguments?["mute"] is { } mute) Muted = mute.GetValue<bool>();
            JsonNode? result = command switch
            {
                "GET_VOICE_SETTINGS" or "SET_VOICE_SETTINGS" => new JsonObject { ["mute"] = Muted, ["deaf"] = false },
                "GET_SELECTED_VOICE_CHANNEL" => Channel?.DeepClone(),
                "GET_GUILD" => new JsonObject { ["name"] = "QuantumDev" },
                _ => null,
            };
            return Task.FromResult(result);
        }

        public Task SubscribeAsync(string eventName, JsonObject? arguments = null)
        {
            if (Refused.Contains(eventName)) throw new RemoteException("missing scope");
            Subscriptions.Add($"+{eventName} {arguments?["channel_id"]}".TrimEnd());
            return Task.CompletedTask;
        }

        public Task UnsubscribeAsync(string eventName, JsonObject? arguments = null)
        {
            Subscriptions.Add($"-{eventName} {arguments?["channel_id"]}".TrimEnd());
            return Task.CompletedTask;
        }

        public Task AuthorizeAsync() => Task.CompletedTask;

        public Task ReconnectAsync() => Task.CompletedTask;
    }

    private readonly FakeSession _session = new();
    private readonly VoiceTracker _voice;
    private bool _allowRejoin = true;

    public DiscordRemoteTests() => _voice = new VoiceTracker(_session, _ => { });

    private DiscordRemote Remote() => new(_session, _voice, () => _allowRejoin);

    private static JsonObject ChannelData(string id = "111") => new()
    {
        ["id"] = id,
        ["name"] = "General",
        ["guild_id"] = "7",
        ["voice_states"] = new JsonArray(
            new JsonObject { ["user"] = new JsonObject { ["id"] = Me, ["username"] = "me" }, ["voice_state"] = new JsonObject() },
            new JsonObject
            {
                ["nick"] = "friend",
                ["user"] = new JsonObject { ["id"] = "9", ["username"] = "f" },
                ["voice_state"] = new JsonObject { ["self_mute"] = true, ["self_deaf"] = true },
            }),
    };

    private Task AuthorizedAsync() => _voice.OnSessionAsync(new CoreSession(true, true, "me", Me, "Подключено"));

    [Theory]
    [InlineData("rpc rpc.voice.read identify")]
    [InlineData("rpc+rpc.voice.read+identify")]
    [InlineData("rpc, rpc.voice.read\nidentify")]
    [InlineData("https://discord.com/oauth2/authorize?client_id=123&response_type=code&redirect_uri=http%3A%2F%2F127.0.0.1&scope=rpc+rpc.voice.read+identify")]
    [InlineData("https://discord.com/oauth2/authorize?client_id=123&scope=rpc%20rpc.voice.read%20identify%20rpc")]
    public void Scopes_are_read_the_way_the_developer_portal_gives_them(string text)
    {
        var parsed = AppCredentials.Parse(text);

        Assert.Equal(["rpc", "rpc.voice.read", "identify"], parsed.Scopes);
        if (text.StartsWith("https", StringComparison.Ordinal)) Assert.Equal("123", parsed.ClientId);
    }

    [Fact]
    public void The_generator_link_also_gives_the_redirect()
    {
        var parsed = AppCredentials.Parse("https://discord.com/oauth2/authorize?client_id=1&redirect_uri=http%3A%2F%2F127.0.0.1%3A5000&scope=rpc");

        Assert.Equal("http://127.0.0.1:5000", parsed.RedirectUri);
    }

    [Fact]
    public async Task After_authorization_it_subscribes_and_reads_voice_and_channel()
    {
        _session.Muted = true;
        _session.Channel = ChannelData();

        await AuthorizedAsync();

        Assert.Contains("+SCREENSHARE_STATE_UPDATE", _session.Subscriptions);
        Assert.Contains("+SPEAKING_START 111", _session.Subscriptions);
        var state = _voice.State;
        Assert.True(state is { Connected: true, Authorized: true, Muted: true, User: "me" });
        Assert.Equal("QuantumDev", state.Channel!.GuildName);
        Assert.Equal(new RemoteMember("9", "friend", true, true, false), state.Channel.Members[1]);
    }

    [Fact]
    public async Task A_missing_scope_for_streams_does_not_break_the_rest()
    {
        _session.Refused.Add("SCREENSHARE_STATE_UPDATE");
        _session.Muted = true;

        await AuthorizedAsync();

        Assert.True(_voice.State.Muted);
        Assert.Null(_voice.State.Streaming);
    }

    [Fact]
    public async Task Follows_speaking_ping_stream_and_channel_changes()
    {
        _session.Channel = ChannelData();
        await AuthorizedAsync();

        await _voice.OnEventAsync("SPEAKING_START", new JsonObject { ["user_id"] = "9" });
        Assert.True(_voice.State.Channel!.Members[1].Speaking);

        await _voice.OnEventAsync("VOICE_CONNECTION_STATUS", new JsonObject { ["state"] = "VOICE_CONNECTED", ["last_ping"] = 48, ["average_ping"] = 51.5 });
        Assert.Equal((48d, 51.5d), (_voice.State.PingMs!.Value, _voice.State.AveragePingMs!.Value));

        await _voice.OnEventAsync("SCREENSHARE_STATE_UPDATE", new JsonObject { ["active"] = true });
        Assert.True(_voice.State.Streaming);

        _session.Channel = ChannelData("222");
        await _voice.OnEventAsync("VOICE_CHANNEL_SELECT", new JsonObject { ["channel_id"] = "222" });
        Assert.Equal("222", _voice.State.Channel!.Id);
        Assert.Contains("-SPEAKING_START 111", _session.Subscriptions);
        Assert.Contains("+SPEAKING_START 222", _session.Subscriptions);

        _session.Channel = null;
        await _voice.OnEventAsync("VOICE_CHANNEL_SELECT", new JsonObject { ["channel_id"] = null });
        Assert.Null(_voice.State.Channel);
    }

    [Fact]
    public async Task Losing_the_connection_forgets_the_voice_but_not_the_subscriptions()
    {
        _session.Channel = ChannelData();
        await AuthorizedAsync();

        await _voice.OnSessionAsync(new CoreSession(false, false, null, null, "Discord не запущен"));
        Assert.Equal(new RemoteState(Status: "Discord не запущен"), _voice.State);

        _session.Subscriptions.Clear();
        await AuthorizedAsync();

        // Ядро само вернуло подписки на канал, а пульт не подписывается на него второй раз.
        Assert.DoesNotContain("+SPEAKING_START 111", _session.Subscriptions);
        Assert.Equal("111", _voice.State.Channel!.Id);
    }

    [Fact]
    public async Task Mute_and_deafen_set_or_toggle()
    {
        await AuthorizedAsync();
        _session.Commands.Clear();

        await Remote().MuteAsync(null);
        await Remote().DeafenAsync(true);

        Assert.Equal([("SET_VOICE_SETTINGS", """{"mute":true}"""), ("SET_VOICE_SETTINGS", """{"deaf":true}""")], _session.Commands);
        Assert.True(_voice.State.Muted);
    }

    [Fact]
    public async Task Without_connection_or_authorization_it_says_what_is_missing()
    {
        _voice.Reset("Discord не запущен");
        var ex = await Assert.ThrowsAsync<RemoteException>(() => Remote().LeaveAsync());
        Assert.Equal("Discord не запущен", ex.Message);

        await _voice.OnSessionAsync(new CoreSession(true, false, "me", Me, "Подключено. Нужна авторизация"));
        ex = await Assert.ThrowsAsync<RemoteException>(() => Remote().MuteAsync(true));
        Assert.Contains("авторизация", ex.Message);
        Assert.Empty(_session.Commands);
    }

    [Fact]
    public async Task The_remote_asks_for_authorization_only_when_the_core_does()
    {
        await _voice.OnSessionAsync(new CoreSession(true, false, "me", Me, "Подключено"));
        Assert.False(_voice.State.NeedsAuthorization);

        await _voice.OnSessionAsync(new CoreSession(true, false, "me", Me, "Подключено. Нужна авторизация", NeedsAuthorization: true));
        Assert.True(_voice.State.NeedsAuthorization);

        await _voice.OnSessionAsync(new CoreSession(false, false, null, null, "Discord не запущен", NeedsAuthorization: true));
        Assert.False(_voice.State.NeedsAuthorization);
    }

    [Fact]
    public async Task Leaving_works_only_when_there_is_a_channel()
    {
        await AuthorizedAsync();
        Assert.Equal(RemoteOutcome.Nothing, await Remote().LeaveAsync());

        _session.Channel = ChannelData();
        await _voice.RefreshChannelAsync();
        _session.Commands.Clear();

        Assert.Equal(RemoteOutcome.Done, await Remote().LeaveAsync());
        Assert.Equal(("SELECT_VOICE_CHANNEL", """{"channel_id":null,"force":true}"""), _session.Commands.Single());
    }

    private async Task InChannelAsync(bool? streaming)
    {
        _session.Channel = ChannelData();
        await AuthorizedAsync();
        if (streaming is { } live) await _voice.OnEventAsync("SCREENSHARE_STATE_UPDATE", new JsonObject { ["active"] = live });
        _session.Commands.Clear();
    }

    [Fact]
    public async Task A_live_stream_is_stopped_by_the_direct_command()
    {
        await InChannelAsync(true);

        Assert.Equal(RemoteOutcome.Done, await Remote().StopStreamAsync());
        Assert.Equal("TOGGLE_SCREENSHARE", _session.Commands.Single().Command);
    }

    [Fact]
    public async Task A_stream_that_is_not_running_is_never_toggled_on()
    {
        await InChannelAsync(false);

        Assert.Equal(RemoteOutcome.Nothing, await Remote().StopStreamAsync());
        Assert.Empty(_session.Commands);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public async Task Without_a_direct_way_the_remote_rejoins_the_channel(bool? streaming)
    {
        await InChannelAsync(streaming);
        _session.Refused.Add("TOGGLE_SCREENSHARE");

        Assert.Equal(RemoteOutcome.Rejoined, await Remote().StopStreamAsync());

        Assert.Equal(["""{"channel_id":null,"force":true}""", """{"channel_id":"111","force":true}"""],
            _session.Commands.Where(item => item.Command == "SELECT_VOICE_CHANNEL").Select(item => item.Args));
    }

    // #<UNRV>
    [Fact]
    public async Task A_window_replaces_the_stream_without_stopping_it()
    {
        await InChannelAsync(true);
        var remote = new DiscordRemote(_session, _voice, () => true, TimeSpan.FromSeconds(3));

        var start = remote.StartStreamAsync(77);
        await _voice.OnEventAsync("SCREENSHARE_STATE_UPDATE", new JsonObject { ["active"] = true, ["pid"] = 77 });

        Assert.Equal(RemoteOutcome.Done, await start);
        Assert.Equal(("TOGGLE_SCREENSHARE", """{"pid":77}"""), (_session.Commands.Single().Command, _session.Commands.Single().Args));
        Assert.Equal(RemoteOutcome.Nothing, await remote.StartStreamAsync(77));
    }

    // #<UNRV>
    [Fact]
    public async Task A_window_discord_does_not_know_is_an_error()
    {
        await InChannelAsync(true);
        var start = new DiscordRemote(_session, _voice, () => true, TimeSpan.FromMilliseconds(600)).StartStreamAsync(77);
        await _voice.OnEventAsync("SCREENSHARE_STATE_UPDATE", new JsonObject { ["active"] = true, ["pid"] = 77 });
        await _voice.OnEventAsync("SCREENSHARE_STATE_UPDATE", new JsonObject { ["active"] = false });

        await Assert.ThrowsAsync<RemoteException>(() => start);
    }

    [Fact]
    public async Task Stopping_watching_rejoins_and_can_be_forbidden()
    {
        await InChannelAsync(false);
        Assert.Equal(RemoteOutcome.Rejoined, await Remote().StopWatchingAsync());

        _session.Commands.Clear();
        _allowRejoin = false;
        await Assert.ThrowsAsync<RemoteException>(() => Remote().StopWatchingAsync());
        Assert.Empty(_session.Commands);
    }

    [Fact]
    public async Task Stream_actions_need_a_channel()
    {
        await AuthorizedAsync();

        await Assert.ThrowsAsync<RemoteException>(() => Remote().StopStreamAsync());
        await Assert.ThrowsAsync<RemoteException>(() => Remote().StopWatchingAsync());
    }
}
