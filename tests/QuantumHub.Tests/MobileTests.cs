using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;
using QuantumHub.Plugin.Mobile;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Связь с телефоном: настоящий TLS на loopback, телефон — та же библиотека, что в приложении.</summary>
public sealed class MobileTests : IAsyncDisposable
{
    private const string DeviceId = "phone-0001-test";
    private static readonly DeviceInfo Phone = new() { Name = "Test phone", Model = "Pixel Test", Os = "Android 15", Features = { "screen" } };

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "qh-tests", "mobile-" + Guid.NewGuid().ToString("N"));
    private readonly List<IAsyncDisposable> _cleanup = [];

    private (MobileServer Server, HubIdentity Identity) Server(Func<PairingRequest, CancellationToken, Task<bool>>? approve = null, string folder = "")
    {
        var dir = Path.Combine(_dir, folder);
        var identity = HubIdentity.LoadOrCreate(dir, "Test hub");
        var server = new MobileServer(new MobileServerOptions
        {
            Port = 0,
            DiscoveryPort = 0,
            Address = IPAddress.Loopback,
            HubName = "Test hub",
            ConfirmTimeout = TimeSpan.FromSeconds(5),
        }, identity, new DeviceStore(dir))
        {
            ApprovePairing = approve ?? ((_, _) => Task.FromResult(true)),
        };
        server.Start();
        _cleanup.Add(server);
        return (server, identity);
    }

    private static Task<PairedHub> PairAsync(MobileServer server, Action<string>? code = null) =>
        PhoneLink.PairAsync("127.0.0.1", server.Port, DeviceId, Phone, code ?? (_ => { }), CancellationToken.None);

    [Fact]
    public async Task Pairing_shows_the_same_code_on_both_sides_and_lets_the_phone_in()
    {
        string? hubCode = null;
        var (server, identity) = Server((request, _) =>
        {
            hubCode = request.Code;
            return Task.FromResult(true);
        });
        string? phoneCode = null;

        var hub = await PairAsync(server, c => phoneCode = c);

        Assert.Matches("^[0-9]{3} [0-9]{3}$", phoneCode!);
        Assert.Equal(phoneCode, hubCode);
        Assert.Equal(identity.Fingerprint, hub.Fingerprint);
        Assert.Equal(32, hub.Token.Length);

        var online = new TaskCompletionSource<DeviceSession>();
        server.DeviceOnline += s => online.TrySetResult(s);
        var (link, welcome) = await PhoneLink.OpenAsync(hub, DeviceId, Phone, _ => { }, CancellationToken.None);
        await using var _ = link;

        Assert.Equal("Test hub", welcome.HubName);
        var session = await online.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(DeviceId, session.Id);
        Assert.Contains("screen", session.Info.Features);
    }

    [Fact]
    public async Task A_declined_pairing_gives_no_token()
    {
        var (server, _) = Server((_, _) => Task.FromResult(false));

        var error = await Assert.ThrowsAsync<LinkException>(() => PairAsync(server));
        Assert.Equal(LinkStatus.LinkDenied, error.Status);
    }

    [Fact]
    public async Task An_unpaired_phone_or_a_wrong_token_is_turned_away()
    {
        var (server, identity) = Server();
        var fake = new PairedHub("x", "x", "127.0.0.1", server.Port, identity.Fingerprint, LinkSecurity.NewSecret());

        var error = await Assert.ThrowsAsync<LinkException>(() => PhoneLink.OpenAsync(fake, DeviceId, Phone, _ => { }, CancellationToken.None));
        Assert.Equal(LinkStatus.LinkDenied, error.Status);

        var real = await PairAsync(server);
        error = await Assert.ThrowsAsync<LinkException>(() => PhoneLink.OpenAsync(real with { Token = LinkSecurity.NewSecret() }, DeviceId, Phone, _ => { }, CancellationToken.None));
        Assert.Equal(LinkStatus.LinkDenied, error.Status);
    }

    [Fact]
    public async Task A_different_hub_certificate_is_refused_after_pairing()
    {
        var (server, _) = Server();
        var hub = await PairAsync(server);

        await Assert.ThrowsAsync<HubIdentityException>(() =>
            PhoneLink.OpenAsync(hub with { Fingerprint = LinkSecurity.NewSecret() }, DeviceId, Phone, _ => { }, CancellationToken.None));
    }

    [Fact]
    public async Task A_forgotten_phone_cannot_come_back()
    {
        var (server, _) = Server();
        var hub = await PairAsync(server);
        var (link, _) = await PhoneLink.OpenAsync(hub, DeviceId, Phone, _ => { }, CancellationToken.None);

        Assert.True(await server.ForgetAsync(DeviceId));
        await link.Closed.WaitAsync(TimeSpan.FromSeconds(5));

        var error = await Assert.ThrowsAsync<LinkException>(() => PhoneLink.OpenAsync(hub, DeviceId, Phone, _ => { }, CancellationToken.None));
        Assert.Equal(LinkStatus.LinkDenied, error.Status);
    }

    [Fact]
    public async Task The_hub_calls_the_phone_and_gets_its_events_and_streams()
    {
        var (server, _) = Server();
        var hub = await PairAsync(server);
        var online = new TaskCompletionSource<DeviceSession>();
        server.DeviceOnline += s => online.TrySetResult(s);
        var gotEvent = new TaskCompletionSource<string>();
        server.EventReceived += (_, topic, payload) => gotEvent.TrySetResult(topic + ":" + payload.AsText());
        var frames = new List<int>();
        var ended = new TaskCompletionSource();
        server.StreamReceived += (_, stream, payload, end) =>
        {
            lock (frames) if (!payload.IsEmpty) frames.Add(payload.Data.Length);
            if (end) ended.TrySetResult();
        };

        var (link, _) = await PhoneLink.OpenAsync(hub, DeviceId, Phone,
            l => l.Handle("echo.upper", (request, _) => ValueTask.FromResult(LinkPayload.Json(request.Payload.AsJson<string>()!.ToUpperInvariant()))),
            CancellationToken.None);
        await using var _ = link;
        var session = await online.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var reply = await session.Link.CallAsync("echo.upper", LinkPayload.Json("hello"));
        Assert.Equal("HELLO", reply.AsJson<string>());

        var missing = await Assert.ThrowsAsync<LinkException>(() => session.Link.CallAsync("nope"));
        Assert.Equal(LinkStatus.LinkNotFound, missing.Status);

        link.Publish("battery", LinkPayload.Json(80));
        Assert.Equal("battery:80", await gotEvent.Task.WaitAsync(TimeSpan.FromSeconds(5)));

        for (var i = 1; i <= 5; i++) await link.SendStreamAsync(7, new LinkPayload("image/jpeg", new byte[i * 1000]));
        await link.SendStreamAsync(7, LinkPayload.Empty, end: true);
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        lock (frames) Assert.Equal([1000, 2000, 3000, 4000, 5000], frames);
    }

    [Fact]
    public async Task The_phone_finds_the_hub_by_broadcast()
    {
        var (server, identity) = Server();

        var found = await LinkDiscovery.FindAsync(TimeSpan.FromSeconds(1), CancellationToken.None, server.DiscoveryPort);

        var hub = Assert.Single(found, h => h.HubId == identity.Id);
        Assert.Equal(server.Port, hub.Port);
        Assert.Equal(identity.Fingerprint, hub.Fingerprint);
    }

    // #<UNRV>
    [Fact]
    public async Task The_phone_finds_its_hub_at_a_new_address()
    {
        var (server, _) = Server();
        var hub = await PairAsync(server);

        var (link, _, actual) = await HubFinder.OpenAsync(hub with { Port = FreePort() }, DeviceId, Phone, _ => { }, CancellationToken.None, server.DiscoveryPort);
        await using var _ = link;

        Assert.Equal(server.Port, actual.Port);
        Assert.Equal(hub.Token, actual.Token);
    }

    // #<UNRV>
    [Fact]
    public async Task A_stranger_at_the_old_address_does_not_stop_the_phone()
    {
        var (server, _) = Server();
        var (stranger, _) = Server(folder: "stranger");
        var hub = await PairAsync(server);
        var misplaced = hub with { Port = stranger.Port };

        var (link, _, actual) = await HubFinder.OpenAsync(misplaced, DeviceId, Phone, _ => { }, CancellationToken.None, server.DiscoveryPort);
        await using var _ = link;
        Assert.Equal(server.Port, actual.Port);

        // Своего в сети нет: секрет чужому не отправлен, а телефон узнаёт, что это не тот ПК.
        await Assert.ThrowsAsync<HubIdentityException>(() =>
            HubFinder.OpenAsync(misplaced, DeviceId, Phone, _ => { }, CancellationToken.None, stranger.DiscoveryPort));
    }

    // #<UNRV>
    [Fact]
    public async Task A_silent_address_does_not_hold_the_phone_forever()
    {
        // Соединение принято, но TLS никто не начинает: так выглядит сеть, пропавшая посреди подключения.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;

        await Assert.ThrowsAsync<TimeoutException>(() =>
            PhoneLink.ConnectTlsAsync("127.0.0.1", port, null, CancellationToken.None, TimeSpan.FromMilliseconds(300)).WaitAsync(TimeSpan.FromSeconds(5)));
    }

    // #<UNRV>
    [Fact]
    public async Task A_pause_ends_at_once_when_the_network_is_back()
    {
        var retry = new LinkRetry { First = TimeSpan.FromMilliseconds(1), Offline = TimeSpan.FromMinutes(5) };

        var pause = retry.WaitAsync(CancellationToken.None);
        Assert.False(pause.IsCompleted);
        retry.HasNetwork = true;
        retry.Wake();
        await pause.WaitAsync(TimeSpan.FromSeconds(5));

        // Нажатие во время самой попытки не теряется, но действует один раз.
        retry.HasNetwork = false;
        retry.Wake();
        await retry.WaitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        using var stop = new CancellationTokenSource();
        pause = retry.WaitAsync(stop.Token);
        await Task.Delay(50);
        Assert.False(pause.IsCompleted);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pause);
    }

    [Fact]
    public void The_code_depends_on_every_input()
    {
        var fingerprint = LinkSecurity.NewSecret();
        var hubNonce = LinkSecurity.NewSecret();
        var phoneNonce = LinkSecurity.NewSecret();
        var code = LinkSecurity.Sas(fingerprint, DeviceId, hubNonce, phoneNonce);

        Assert.Equal(code, LinkSecurity.Sas(fingerprint, DeviceId, hubNonce, phoneNonce));
        Assert.NotEqual(code, LinkSecurity.Sas(LinkSecurity.NewSecret(), DeviceId, hubNonce, phoneNonce));
        Assert.True(LinkSecurity.Verify(LinkSecurity.Commit(phoneNonce), phoneNonce));
        Assert.False(LinkSecurity.Verify(LinkSecurity.Commit(phoneNonce), hubNonce));
    }

    [Fact]
    public async Task The_plugin_forwards_calls_and_streams_through_the_hub()
    {
        await using var test = await TestHub.StartAsync(null, TestHub.Mobile);
        await using var client = await test.ConnectAsync();
        await client.CallAsync("hub", "hub.config.set", HubPayload.Proto(new ConfigSetRequest { PluginId = TestHub.Mobile, Key = "discovery", Json = "false" }));
        await client.CallAsync("hub", "hub.config.set", HubPayload.Proto(new ConfigSetRequest { PluginId = TestHub.Mobile, Key = "port", Json = FreePort().ToString() }));

        MobileStatus? status = null;
        for (var i = 0; i < 50 && status?.Port is null or 0 or LinkDiscovery.DefaultPort; i++)
        {
            await Task.Delay(100);
            status = (await client.CallAsync("cap:mobile.link", "mobile.status")).AsJson<MobileStatus>();
        }
        Assert.NotEqual(LinkDiscovery.DefaultPort, status!.Port);

        // Пользователь жмёт «Подключить» на странице плагина, как только там появится запрос.
        var pairing = PhoneLink.PairAsync("127.0.0.1", status.Port, DeviceId, Phone, _ => { }, CancellationToken.None);
        while (!pairing.IsCompleted)
        {
            await client.CallAsync("hub", "hub.ui.event", HubPayload.Proto(new UiEvent { PluginId = TestHub.Mobile, PageId = "main", NodeId = "pair.accept", Event = "click" }));
            await Task.WhenAny(pairing, Task.Delay(100));
        }
        var hub = await pairing;

        var online = new TaskCompletionSource<MobileDevice>();
        await client.SubscribeAsync(MobilePlugin.OnlineTopic, e => online.TrySetResult(e.Payload.AsJson<MobileDevice>()!));
        var frame = new TaskCompletionSource<HubPayload>();
        await client.SubscribeAsync(MobilePlugin.StreamTopic(DeviceId, 3), e => frame.TrySetResult(e.Payload));

        var (link, _) = await PhoneLink.OpenAsync(hub, DeviceId, Phone,
            l => l.Handle("device.info", (_, _) => ValueTask.FromResult(LinkPayload.Json(new { battery = 55 }))), CancellationToken.None);
        await using var _ = link;
        Assert.Equal(DeviceId, (await online.Task.WaitAsync(TimeSpan.FromSeconds(5))).Id);

        var devices = (await client.CallAsync("cap:mobile.link", "mobile.devices")).AsJson<List<MobileDevice>>()!;
        Assert.True(Assert.Single(devices).Online);

        var info = await client.CallAsync("cap:mobile.link", "mobile.call", HubPayload.Json(new { device = DeviceId, method = "device.info" }));
        Assert.Equal(55, info.AsJson<JsonElement>().GetProperty("battery").GetInt32());

        var refused = await Assert.ThrowsAsync<HubCallException>(async () =>
            await client.CallAsync("cap:mobile.link", "mobile.call", HubPayload.Json(new { device = DeviceId, method = "link.hello" })));
        Assert.Equal(StatusCode.InvalidArgument, refused.Status);

        await link.SendStreamAsync(3, new LinkPayload("image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF }));
        var received = await frame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("image/jpeg", received.ContentType);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF }, received.Data.ToArray());
    }

    [Fact]
    public async Task A_plugin_panel_reaches_the_phone_and_only_registered_panels_are_callable()
    {
        await using var test = await TestHub.StartAsync(null, TestHub.Mobile);
        await using var client = await test.ConnectAsync();
        await client.CallAsync("hub", "hub.config.set", HubPayload.Proto(new ConfigSetRequest { PluginId = TestHub.Mobile, Key = "discovery", Json = "false" }));
        await client.CallAsync("hub", "hub.config.set", HubPayload.Proto(new ConfigSetRequest { PluginId = TestHub.Mobile, Key = "port", Json = FreePort().ToString() }));
        MobileStatus? status = null;
        for (var i = 0; i < 50 && status?.Port is null or 0 or LinkDiscovery.DefaultPort; i++)
        {
            await Task.Delay(100);
            status = (await client.CallAsync("cap:mobile.link", "mobile.status")).AsJson<MobileStatus>();
        }

        // Плагин с пультом — здесь его играет тестовый клиент.
        await using var app = await test.ConnectAsync("test.panel.app");
        JsonElement? pressed = null;
        app.Handle("panel.get", (_, _) => ValueTask.FromResult(HubPayload.Json(new { title = "Test", tiles = new[] { new { id = "go", caption = "C", value = "V" } } })));
        app.Handle("panel.press", (request, _) =>
        {
            pressed = request.Payload.AsJson<JsonElement>();
            return ValueTask.FromResult(HubPayload.Json(new { message = "ok" }));
        });
        await app.CallAsync("cap:mobile.link", "panels.register", HubPayload.Json(new { id = "main", title = "Test panel" }));

        var pairing = PhoneLink.PairAsync("127.0.0.1", status!.Port, DeviceId, Phone, _ => { }, CancellationToken.None);
        while (!pairing.IsCompleted)
        {
            await client.CallAsync("hub", "hub.ui.event", HubPayload.Proto(new UiEvent { PluginId = TestHub.Mobile, PageId = "main", NodeId = "pair.accept", Event = "click" }));
            await Task.WhenAny(pairing, Task.Delay(100));
        }
        var changed = new TaskCompletionSource<string>();
        var (link, _) = await PhoneLink.OpenAsync(await pairing, DeviceId, Phone,
            l => l.EventReceived += (topic, payload) => { if (topic == "panel.changed") changed.TrySetResult(payload.AsText()); }, CancellationToken.None);
        await using var _ = link;

        var list = (await link.CallAsync("panels.list")).AsJson<List<JsonElement>>()!;
        var panel = Assert.Single(list);
        Assert.Equal("test.panel.app", panel.GetProperty("owner").GetString());

        var model = (await link.CallAsync("panel.get", LinkPayload.Json(new { owner = "test.panel.app", id = "main" }))).AsJson<JsonElement>();
        Assert.Equal("V", model.GetProperty("tiles")[0].GetProperty("value").GetString());

        var reply = (await link.CallAsync("panel.press", LinkPayload.Json(new { owner = "test.panel.app", id = "main", tile = "go" }))).AsJson<JsonElement>();
        Assert.Equal("ok", reply.GetProperty("message").GetString());
        Assert.Equal("go", pressed!.Value.GetProperty("tile").GetString());
        Assert.Equal(DeviceId, pressed.Value.GetProperty("device").GetString());

        // Чужой плагин через пульт не позвать.
        var refused = await Assert.ThrowsAsync<LinkException>(() => link.CallAsync("panel.get", LinkPayload.Json(new { owner = "qh.mobile", id = "main" })));
        Assert.Equal(LinkStatus.LinkNotFound, refused.Status);

        await app.PublishAsync("mobile.panel.changed", HubPayload.Json(new { id = "main" }));
        Assert.Contains("test.panel.app", await changed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var item in _cleanup) await item.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
