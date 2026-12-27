using System.IO.Pipes;
using System.Text.Json.Nodes;
using QuantumHub.Plugin.Discord;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>
/// Протокол Discord и сессии аппов на подделке: настоящий именованный пайп, но со случайным именем и с поддельным
/// сервером на другом конце. Настоящий Discord здесь не затрагивается.
/// </summary>
public class DiscordTests
{
    private const string Channel = "111";

    internal sealed class FakeDiscord : IDiscordConnector, IAsyncDisposable
    {
        private readonly List<NamedPipeServerStream> _servers = [];
        private NamedPipeServerStream? _current;

        public bool Running { get; set; } = true;
        public int Connections { get; private set; }
        public string? RejectWith { get; set; }
        public HashSet<string> ValidTokens { get; } = ["good"];
        public List<JsonObject> Commands { get; } = [];

        /// <summary>Client ID каждого рукопожатия и команды каждого соединения.</summary>
        public List<(string ClientId, JsonObject Command)> ByClient { get; } = [];

        /// <summary>Client ID каждого рукопожатия.</summary>
        public List<string> Handshakes { get; } = [];

        /// <summary>Сколько раз пришла команда.</summary>
        public int ByClientCount(string command)
        {
            lock (Commands) return Commands.Count(item => item["cmd"]!.GetValue<string>() == command);
        }

        /// <summary>Сколько соединений сейчас открыто.</summary>
        public int Open => _open;

        private int _open;
        public bool VoiceMute { get; set; }
        public string? SelectedChannel { get; set; }
        public bool DenyAuthorize { get; set; }

        public async Task<Stream?> ConnectAsync(CancellationToken token)
        {
            if (!Running) return null;

            var name = $"qh-fake-discord-{Guid.NewGuid():N}";
            var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            var accept = server.WaitForConnectionAsync(token);
            await client.ConnectAsync(5000, token);
            await accept;

            Connections++;
            _servers.Add(server);
            _current = server;
            _ = Task.Run(() => ServeAsync(server), CancellationToken.None);
            return client;
        }

        private async Task ServeAsync(NamedPipeServerStream server)
        {
            var clientId = string.Empty;
            Interlocked.Increment(ref _open);
            try
            {
                while (true)
                {
                    var (opcode, payload) = await DiscordFrame.ReadAsync(server, CancellationToken.None);
                    if (opcode == DiscordOpcode.Handshake)
                    {
                        clientId = payload?["client_id"]?.GetValue<string>() ?? string.Empty;
                        lock (Commands) Handshakes.Add(clientId);
                        await HandshakeAsync(server);
                    }
                    else if (opcode == DiscordOpcode.Frame)
                    {
                        lock (Commands)
                        {
                            Commands.Add(payload!.AsObject());
                            ByClient.Add((clientId, payload!.AsObject()));
                        }

                        await RespondAsync(server, payload!.AsObject());
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException)
            {
                // Клиент ушёл.
            }
            finally
            {
                Interlocked.Decrement(ref _open);
            }
        }

        /// <summary>Команды SET_ACTIVITY по Client ID в порядке прихода.</summary>
        public List<(string ClientId, JsonNode? Activity)> Activities()
        {
            lock (Commands)
                return ByClient.Where(item => item.Command["cmd"]!.GetValue<string>() == "SET_ACTIVITY")
                    .Select(item => (item.ClientId, item.Command["args"]?["activity"]?.DeepClone())).ToList();
        }

        private async Task HandshakeAsync(Stream server)
        {
            if (RejectWith is not null)
            {
                await DiscordFrame.WriteAsync(server, DiscordOpcode.Close, new JsonObject { ["code"] = 4000, ["message"] = RejectWith }, CancellationToken.None);
                return;
            }

            await SendAsync(server, new JsonObject
            {
                ["cmd"] = "DISPATCH",
                ["evt"] = "READY",
                ["data"] = new JsonObject { ["user"] = new JsonObject { ["id"] = "42", ["username"] = "tester" } },
            });
        }

        /// <summary>Настоящий Discord пишет кадры по одному, а здесь пишут и ответы, и сам тест.</summary>
        private readonly SemaphoreSlim _writeGate = new(1, 1);

        private async Task WriteFrameAsync(Stream server, DiscordOpcode opcode, JsonObject frame)
        {
            await _writeGate.WaitAsync();
            try
            {
                await DiscordFrame.WriteAsync(server, opcode, frame, CancellationToken.None);
            }
            finally
            {
                _writeGate.Release();
            }
        }

        private Task SendAsync(Stream server, JsonObject frame) => WriteFrameAsync(server, DiscordOpcode.Frame, frame);

        private async Task RespondAsync(Stream server, JsonObject request)
        {
            var command = request["cmd"]!.GetValue<string>();
            var args = request["args"] as JsonObject;
            var response = new JsonObject { ["cmd"] = command, ["nonce"] = request["nonce"]!.GetValue<string>() };

            void Fail(int code, string message)
            {
                response["evt"] = "ERROR";
                response["data"] = new JsonObject { ["code"] = code, ["message"] = message };
            }

            switch (command)
            {
                case "AUTHORIZE" when DenyAuthorize:
                    Fail(5000, "OAuth2 Error: access_denied");
                    break;
                case "AUTHORIZE":
                    response["data"] = new JsonObject { ["code"] = "the-code" };
                    break;
                case "AUTHENTICATE" when !ValidTokens.Contains(args!["access_token"]!.GetValue<string>()):
                    Fail(4009, "Invalid token");
                    break;
                case "SET_VOICE_SETTINGS":
                    if (args!["mute"] is { } mute) VoiceMute = mute.GetValue<bool>();
                    response["data"] = new JsonObject { ["mute"] = VoiceMute, ["deaf"] = false };
                    break;
                case "GET_VOICE_SETTINGS":
                    response["data"] = new JsonObject { ["mute"] = VoiceMute, ["deaf"] = false };
                    break;
                case "GET_SELECTED_VOICE_CHANNEL":
                    response["data"] = SelectedChannel is null ? null : ChannelData();
                    break;
                case "GET_GUILD":
                    response["data"] = new JsonObject { ["name"] = "QuantumDev" };
                    break;
                default:
                    response["data"] = new JsonObject();
                    break;
            }

            await SendAsync(server, response);
        }

        private JsonObject ChannelData() => new()
        {
            ["id"] = SelectedChannel,
            ["name"] = "General",
            ["guild_id"] = "7",
            ["voice_states"] = new JsonArray(new JsonObject
            {
                ["nick"] = "friend",
                ["user"] = new JsonObject { ["id"] = "9", ["username"] = "f" },
                ["voice_state"] = new JsonObject { ["self_mute"] = true },
            }),
        };

        public Task PushAsync(string name, JsonObject data) =>
            SendAsync(_current!, new JsonObject { ["cmd"] = "DISPATCH", ["evt"] = name, ["data"] = data });

        public Task PingAsync() => WriteFrameAsync(_current!, DiscordOpcode.Ping, new JsonObject { ["n"] = 1 });

        public void Drop() => _current!.Dispose();

        public bool Saw(string command, string? eventName = null)
        {
            lock (Commands) return Commands.Exists(item => item["cmd"]!.GetValue<string>() == command && (eventName is null || item["evt"]?.GetValue<string>() == eventName));
        }

        public ValueTask DisposeAsync()
        {
            foreach (var server in _servers) server.Dispose();
            return default;
        }
    }

    private sealed class FakeTokens : ITokenService
    {
        public string? ExchangedCode { get; private set; }
        public bool RefreshFails { get; set; }
        /// <summary>Чем кончается обновление вместо ответа: сеть пропала или не дождались.</summary>
        public Exception? Network { get; set; }

        public Task<DiscordTokens> ExchangeAsync(string code, SessionOptions options, CancellationToken token)
        {
            ExchangedCode = code;
            return Task.FromResult(new DiscordTokens("good", "refresh"));
        }

        public Task<DiscordTokens> RefreshAsync(string refreshToken, SessionOptions options, CancellationToken token) =>
            Network is not null ? throw Network : RefreshFails ? throw new DiscordRpcException(400, "no") : Task.FromResult(new DiscordTokens("good", "refresh2"));
    }

    private sealed class MemoryStore : ITokenStore
    {
        public DiscordTokens? Tokens { get; set; }

        public DiscordTokens? Load() => Tokens;

        public void Save(DiscordTokens? tokens) => Tokens = tokens;
    }

    private readonly FakeDiscord _discord = new();
    private readonly FakeTokens _tokens = new();
    private readonly MemoryStore _store = new();
    private SessionOptions _options = new("123", "secret", "http://127.0.0.1", ["rpc"]);
    private bool _enabled = true;

    private DiscordSession Session() => new(_discord, _tokens, _store, () => _options, () => _enabled,
        (_, token) => Task.Delay(5, token), _ => { });

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 400; i++)
        {
            if (condition()) return;
            await Task.Delay(10);
        }

        Assert.Fail("Условие не выполнилось вовремя.");
    }

    private sealed class Run(DiscordSession session, CancellationTokenSource stop, Task loop) : IAsyncDisposable
    {
        public DiscordSession Session { get; } = session;

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            await loop.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private Run Start()
    {
        var session = Session();
        var stop = new CancellationTokenSource();
        return new Run(session, stop, Task.Run(() => session.RunAsync(stop.Token)));
    }

    [Fact]
    public async Task Frames_use_the_discord_layout()
    {
        using var stream = new MemoryStream();
        await DiscordFrame.WriteAsync(stream, DiscordOpcode.Frame, new JsonObject { ["a"] = 1 }, CancellationToken.None);

        Assert.Equal([1, 0, 0, 0, 7, 0, 0, 0, (byte)'{', (byte)'"', (byte)'a', (byte)'"', (byte)':', (byte)'1', (byte)'}'], stream.ToArray());

        stream.Position = 0;
        var (opcode, payload) = await DiscordFrame.ReadAsync(stream, CancellationToken.None);
        Assert.Equal(DiscordOpcode.Frame, opcode);
        Assert.Equal(1, payload!["a"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_corrupt_length_is_rejected()
    {
        using var stream = new MemoryStream([1, 0, 0, 0, 255, 255, 255, 127]);

        await Assert.ThrowsAsync<InvalidDataException>(() => DiscordFrame.ReadAsync(stream, CancellationToken.None));
    }

    [Fact]
    public async Task A_disabled_session_does_not_touch_discord_until_it_is_enabled()
    {
        _enabled = false;
        await using var run = Start();
        await Until(() => run.Session.State.Status == "Выключено");
        Assert.Equal(0, _discord.Connections);

        _enabled = true;
        await run.Session.ReconnectAsync();

        await Until(() => run.Session.State.Connected);
    }

    [Fact]
    public async Task Connects_with_the_app_client_id_and_learns_the_user_without_any_dialog()
    {
        await using var run = Start();

        await Until(() => run.Session.State.Connected);

        Assert.Equal("tester", run.Session.State.User);
        Assert.False(run.Session.State.Authorized);
        Assert.False(_discord.Saw("AUTHORIZE"));
    }

    [Fact]
    public async Task Waits_for_discord_and_connects_when_it_appears()
    {
        _discord.Running = false;
        await using var run = Start();
        await Until(() => run.Session.State.Status == "Discord не запущен");

        _discord.Running = true;

        await Until(() => run.Session.State.Connected);
    }

    [Fact]
    public async Task Reconnects_after_discord_goes_away()
    {
        await using var run = Start();
        await Until(() => run.Session.State.Connected);

        _discord.Drop();

        await Until(() => _discord.Connections == 2 && run.Session.State.Connected);
    }

    [Fact]
    public async Task A_rejected_handshake_shows_the_reason()
    {
        _discord.RejectWith = "Invalid Client ID";
        await using var run = Start();

        await Until(() => run.Session.State.Status == "Invalid Client ID");

        Assert.False(run.Session.State.Connected);
    }

    [Fact]
    public async Task Answers_discord_pings()
    {
        await using var run = Start();
        await Until(() => run.Session.State.Connected);

        await _discord.PingAsync();
        await run.Session.CommandAsync("GET_GUILDS");

        Assert.True(_discord.Saw("GET_GUILDS"));
    }

    [Fact]
    public async Task Authorizing_exchanges_the_code_and_saves_the_tokens()
    {
        await using var run = Start();
        await Until(() => run.Session.State.Connected);

        await run.Session.AuthorizeAsync();

        Assert.Equal("the-code", _tokens.ExchangedCode);
        Assert.Equal("good", _store.Tokens!.Access);
        Assert.True(run.Session.State.Authorized);
    }

    [Fact]
    public async Task Authorizing_needs_a_secret()
    {
        _options = _options with { ClientSecret = "" };
        await using var run = Start();
        await Until(() => run.Session.State.Connected);

        await Assert.ThrowsAsync<DiscordRpcException>(() => run.Session.AuthorizeAsync());

        Assert.False(_discord.Saw("AUTHORIZE"));
    }

    [Fact]
    public async Task A_denied_dialog_is_an_error_and_saves_nothing()
    {
        _discord.DenyAuthorize = true;
        await using var run = Start();
        await Until(() => run.Session.State.Connected);

        await Assert.ThrowsAsync<DiscordRpcException>(() => run.Session.AuthorizeAsync());

        Assert.Null(_store.Tokens);
        Assert.Contains("access_denied", run.Session.State.Status);
    }

    [Fact]
    public async Task A_saved_token_restores_access_without_a_dialog()
    {
        _store.Tokens = new DiscordTokens("good", "refresh");
        await using var run = Start();

        await Until(() => run.Session.State.Authorized);

        Assert.False(_discord.Saw("AUTHORIZE"));
    }

    // #<UNRV>
    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task Without_network_the_sign_in_is_kept_and_tried_again(Type failure)
    {
        _store.Tokens = new DiscordTokens("expired", "refresh");
        _tokens.Network = (Exception)Activator.CreateInstance(failure)!;
        await using var run = Start();
        await Until(() => _discord.Connections > 2);
        Assert.Equal("refresh", _store.Tokens?.Refresh);

        _tokens.Network = null;
        await Until(() => run.Session.State.Authorized);
        Assert.Equal("refresh2", _store.Tokens?.Refresh);
    }

    [Fact]
    public async Task An_expired_token_is_refreshed()
    {
        _store.Tokens = new DiscordTokens("expired", "refresh");
        await using var run = Start();

        await Until(() => run.Session.State.Authorized);

        Assert.Equal("refresh2", _store.Tokens!.Refresh);
    }

    [Fact]
    public async Task A_dead_refresh_token_asks_for_authorization_again()
    {
        _store.Tokens = new DiscordTokens("expired", "refresh");
        _tokens.RefreshFails = true;
        await using var run = Start();

        await Until(() => run.Session.State.Status.Contains("авторизуйся"));

        Assert.Null(_store.Tokens);
        Assert.True(run.Session.State.Connected);
    }

    [Fact]
    public async Task A_saved_token_never_asks_for_authorization_even_for_a_moment()
    {
        _store.Tokens = new DiscordTokens("good", "refresh");
        var session = Session();
        var asked = false;
        session.StateChanged += () => asked |= session.State.NeedsAuthorization;
        var stop = new CancellationTokenSource();
        var loop = Task.Run(() => session.RunAsync(stop.Token));

        await Until(() => session.State.Authorized);
        await stop.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(asked);
    }

    [Fact]
    public async Task Without_saved_access_the_session_asks_for_authorization_until_it_passes()
    {
        await using var run = Start();

        await Until(() => run.Session.State.NeedsAuthorization);
        Assert.True(run.Session.State.Connected);

        await run.Session.AuthorizeAsync();

        Assert.False(run.Session.State.NeedsAuthorization);
        Assert.True(run.Session.State.Authorized);
    }

    [Fact]
    public async Task A_dead_refresh_token_raises_the_authorization_flag()
    {
        _store.Tokens = new DiscordTokens("expired", "refresh");
        _tokens.RefreshFails = true;
        await using var run = Start();

        await Until(() => run.Session.State.NeedsAuthorization);

        Assert.False(run.Session.State.Authorized);
    }

    private async Task<Run> AuthorizedAsync()
    {
        _store.Tokens = new DiscordTokens("good", null);
        var run = Start();
        await Until(() => run.Session.State.Authorized);
        return run;
    }

    [Fact]
    public async Task A_subscription_waits_for_authorization_and_comes_back_after_a_reconnect()
    {
        _store.Tokens = new DiscordTokens("good", null);
        var session = Session();
        await session.SubscribeAsync("VOICE_SETTINGS_UPDATE");
        Assert.False(_discord.Saw("SUBSCRIBE"));

        var stop = new CancellationTokenSource();
        await using var run = new Run(session, stop, Task.Run(() => session.RunAsync(stop.Token)));
        await Until(() => _discord.Saw("SUBSCRIBE", "VOICE_SETTINGS_UPDATE"));

        _discord.Drop();
        await Until(() => _discord.Connections == 2 && session.State.Authorized);
        await Until(() => _discord.ByClientCount("SUBSCRIBE") == 2);

        await session.UnsubscribeAsync("VOICE_SETTINGS_UPDATE");
        Assert.True(_discord.Saw("UNSUBSCRIBE", "VOICE_SETTINGS_UPDATE"));
    }

    [Fact]
    public async Task Hands_over_every_event_as_it_is()
    {
        await using var run = await AuthorizedAsync();
        var seen = new TaskCompletionSource<string>();
        run.Session.Event += (name, _) => seen.TrySetResult(name);

        await _discord.PushAsync("SCREENSHARE_STATE_UPDATE", new JsonObject { ["active"] = true });

        Assert.Equal("SCREENSHARE_STATE_UPDATE", await seen.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Commands_fail_cleanly_without_a_connection()
    {
        _discord.Running = false;
        await using var run = Start();

        await Assert.ThrowsAsync<DiscordRpcException>(() => run.Session.CommandAsync("GET_GUILDS"));
    }

    [Fact]
    public async Task The_host_gives_each_app_its_own_session_and_closes_them_with_their_owner()
    {
        var host = new SessionHost(_discord, _tokens, _ => new MemoryStore(), _ => true, (_, token) => Task.Delay(5, token), _ => { });
        host.Open("acme.one", new SessionRequest(null, "One", "111"));
        host.Open("acme.two", new SessionRequest("x", "Two", "222"));

        await Until(() => host.Snapshot().All(view => view.State.Connected));
        Assert.Equal(["111", "222"], _discord.Handshakes.Order());
        Assert.Throws<KeyNotFoundException>(() => host.Get("acme.one", "x"));
        Assert.Throws<ArgumentException>(() => host.Open("acme.one", new SessionRequest(null, null, "abc")));

        await host.RemoveOwnerAsync("acme.one");
        Assert.Equal(["acme.two/x"], host.Snapshot().Select(view => view.Id));
        await Until(() => _discord.Open == 1);

        await host.CloseAllAsync();
        await Until(() => _discord.Open == 0);
    }
}
