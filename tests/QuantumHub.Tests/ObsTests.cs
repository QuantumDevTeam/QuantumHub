// #<UNRV>
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Plugin.Obs;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Плагин OBS и скрытие от записи. Сам OBS не нужен: о нём говорит подставной User Activity.</summary>
public sealed class ObsTests
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 1, 2, 3];
    private readonly int _port = FreePort();
    private volatile bool _obs;

    [Fact]
    public async Task Windows_are_hidden_only_while_obs_runs()
    {
        await using var test = await StartAsync(TestHub.Notify);
        await using var activity = await ActivityAsync(test);
        await using var client = await test.ConnectAsync();
        var shown = new BlockingCollection<JsonElement>();
        await client.SubscribeAsync("notify.display", e => shown.Add(e.Payload.AsJson<JsonElement>()));
        var changes = new BlockingCollection<bool>();
        await client.SubscribeAsync("notify.capture", e => changes.Add(e.Payload.AsJson<ObsState>()!.Running));
        await InstallAsync(client);

        await NotifyAsync(client, "default");
        await NotifyAsync(client, "always");
        Assert.Equal(("obs", false), Capture(Take(shown)));
        Assert.Equal("always", Capture(Take(shown)).Mode);

        await SetObsAsync(activity, true);
        Assert.True(Take(changes));
        Assert.True((await client.CallAsync(CaptureGuard.Target, CaptureGuard.StateMethod)).AsJson<ObsState>()!.Running);
        await NotifyAsync(client, null);
        Assert.Equal(("obs", true), Capture(Take(shown)));

        await SetObsAsync(activity, false);
        Assert.False(Take(changes));
    }

    [Fact]
    public async Task A_plugin_started_later_learns_that_obs_already_runs()
    {
        _obs = true;
        await using var test = await StartAsync(TestHub.Notify);
        await using var activity = await ActivityAsync(test);
        await using var client = await test.ConnectAsync();
        await EnableAsync(client, false);
        await InstallAsync(client);
        var shown = new BlockingCollection<JsonElement>();
        await client.SubscribeAsync("notify.display", e => shown.Add(e.Payload.AsJson<JsonElement>()));
        await EnableAsync(client, true);

        // Плагин спрашивает в фоне, чтобы не задерживать запуск.
        for (var i = 0; ; i++)
        {
            await NotifyAsync(client, null);
            if (Capture(Take(shown)).ObsRunning) break;
            Assert.True(i < 50);
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task The_track_widget_gets_the_track_and_its_cover()
    {
        await using var test = await StartAsync();
        await using var activity = await ActivityAsync(test);
        await using var client = await test.ConnectAsync();
        await InstallAsync(client);
        using var web = Web();

        // Без плагина Music виджет просто пуст.
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(web, "track.json")).GetProperty("track").ValueKind);

        await using var player = await test.ConnectAsync("test.player", provides: [new Capability { Name = "media.player", Version = "1.1.0" }]);
        player.Handle("player.current", (_, _) => ValueTask.FromResult(HubPayload.Json(new Track("Song", "Band", "Album", "playing", 5, 200, "c1"))));
        player.Handle("player.thumbnail", (_, _) => ValueTask.FromResult(HubPayload.Bytes(Jpeg)));

        var state = await JsonAsync(web, "track.json");
        var track = state.GetProperty("track");
        Assert.Equal(("Song", "Band", true, 5), (track.GetProperty("title").GetString(), track.GetProperty("artist").GetString(),
            track.GetProperty("playing").GetBoolean(), track.GetProperty("position").GetInt32()));
        Assert.Equal("change", state.GetProperty("look").GetProperty("show").GetString());

        using var cover = await web.GetAsync("cover?id=" + track.GetProperty("cover").GetString());
        Assert.Equal("image/jpeg", cover.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Jpeg, await cover.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync("cover?id=other")).StatusCode);
    }

    [Fact]
    public async Task Widgets_only_answer_reads_from_this_computer()
    {
        await using var test = await StartAsync();
        await using var activity = await ActivityAsync(test);
        await using var client = await test.ConnectAsync();
        await InstallAsync(client);
        using var web = Web();

        foreach (var page in new[] { "track", "notices", "widget.css", "widget.js" })
        {
            using var reply = await web.GetAsync(page);
            Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
            Assert.False(reply.Headers.Contains("Access-Control-Allow-Origin"));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync("plugin.jsonc")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await web.PostAsync("track", null)).StatusCode);

        // Чужой сайт, чьё имя указывает на этот компьютер.
        using var foreign = new HttpRequestMessage(HttpMethod.Get, "track.json") { Headers = { Host = "evil.example" } };
        Assert.False((await web.SendAsync(foreign)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task The_notice_widget_works_only_when_turned_on()
    {
        await using var test = await StartAsync();
        await using var activity = await ActivityAsync(test);
        await using var client = await test.ConnectAsync();
        await InstallAsync(client);
        using var web = Web();
        await client.PublishAsync("notify.display", HubPayload.Json(Notice("a", "First")));
        await Task.Delay(300);

        Assert.Empty(await NoticesAsync(web));

        await client.CallAsync("hub", "hub.config.set", HubPayload.Proto(new ConfigSetRequest { PluginId = TestHub.Obs, Key = "notices", Json = "true" }));
        Assert.Equal(["First"], await NoticesAsync(web));
    }

    [Fact]
    public async Task A_busy_port_leaves_the_rest_working_and_updates_unload()
    {
        using var busy = new HttpListener { Prefixes = { $"http://localhost:{_port}/" } };
        busy.Start();
        await using var test = await StartAsync();
        await using var activity = await ActivityAsync(test);
        await using var client = await test.ConnectAsync();
        await InstallAsync(client);

        Assert.NotNull((await client.CallAsync(TestHub.Obs, CaptureGuard.StateMethod)).AsJson<ObsState>());
        Assert.Equal(string.Empty, (await client.CallAsync(TestHub.Obs, "obs.widgets")).AsJson<JsonElement>().GetProperty("track").GetString());

        busy.Close();
        // Обновление проходит, только если старый код выгрузился и освободил порт.
        for (var i = 0; i < 3; i++)
        {
            await InstallAsync(client);
            using var web = Web();
            Assert.Equal(HttpStatusCode.OK, (await web.GetAsync("track")).StatusCode);
        }
    }

    [Fact]
    public void Notices_expire_replace_each_other_and_respect_the_plugin()
    {
        var time = new ManualTime();
        var feed = new NoticeFeed(time);
        feed.Add(Notice("a", "First"));
        feed.Add(Notice("a", "Second"));
        feed.Add(Notice("b", "Private", CaptureGuard.WithObs));
        feed.Add(Notice(null, "Third", "default"));
        Assert.Equal(["Second", "Third"], feed.Current().Select(notice => notice.Title));

        feed.Hide("a");
        feed.Hide(null);
        Assert.Equal(["Third"], feed.Current().Select(notice => notice.Title));

        time.Now += TimeSpan.FromSeconds(6);
        Assert.Empty(feed.Current());
    }

    [Fact]
    public void A_late_image_joins_the_same_notice()
    {
        var feed = new NoticeFeed(new ManualTime());
        feed.Add(new PcNotification(new PcNotification.Content("music", "Song", null, null, null, ImagePending: true), 5000));
        var before = Assert.Single(feed.Current());

        feed.SetImage(new PcImage("other", "AQID"));
        Assert.Null(Assert.Single(feed.Current()).Image);
        feed.SetImage(new PcImage("music", "AQID"));

        var after = Assert.Single(feed.Current());
        Assert.Equal([1, 2, 3], after.Image!);
        Assert.Equal((before.Id, before.Until, true), (after.Id, after.Until, after.ImagePending));
        Assert.NotEqual(before.ImageVersion, after.ImageVersion);
    }

    private static PcNotification Notice(string? key, string title, string? capture = null) => new(new PcNotification.Content(key, title, null, null, capture), 5000);

    private static (string? Mode, bool ObsRunning) Capture(JsonElement display) =>
        (display.GetProperty("capture").GetString(), display.GetProperty("obsRunning").GetBoolean());

    private static T Take<T>(BlockingCollection<T> items)
    {
        Assert.True(items.TryTake(out var item, TimeSpan.FromSeconds(5)));
        return item;
    }

    private static async Task EnableAsync(HubClient client, bool enabled) =>
        await client.CallAsync("hub", "hub.plugins.enable", HubPayload.Proto(new SetEnabledRequest { Id = TestHub.Notify, Enabled = enabled }));

    private static async Task NotifyAsync(HubClient client, string? capture) =>
        await client.CallAsync("cap:ui.notifications", "notify.show", HubPayload.Json(new { title = "Test", capture }));

    private async Task<TestHub> StartAsync(params string[] plugins)
    {
        var test = await TestHub.StartAsync(null, plugins);
        var config = Path.Combine(test.DataDir, "config");
        Directory.CreateDirectory(config);
        await File.WriteAllTextAsync(Path.Combine(config, $"{TestHub.Obs}.jsonc"), $$"""{ "port": {{_port}} }""");
        return test;
    }

    private async Task<HubClient> ActivityAsync(TestHub test)
    {
        var activity = await test.ConnectAsync("test.activity", provides: [new Capability { Name = "user.activity", Version = "1.2.0" }]);
        activity.Handle("process.watch", (_, _) => ValueTask.FromResult(HubPayload.Empty));
        activity.Handle("process.list", (_, _) => ValueTask.FromResult(HubPayload.Json(new { names = _obs ? new[] { "obs64" } : [] })));
        return activity;
    }

    private async Task SetObsAsync(HubClient activity, bool running)
    {
        _obs = running;
        await activity.PublishAsync("activity.process.changed", HubPayload.Json(new { name = "obs64", running }));
    }

    private static async Task InstallAsync(HubClient client)
    {
        var info = await client.CallAsync<PluginInfo>("hub", "hub.plugins.install", new InstallRequest { Path = TestHub.BuildOutput(TestHub.Obs) });
        Assert.Equal((PluginState.Running, string.Empty), (info.State, info.Error));
    }

    private HttpClient Web() => new() { BaseAddress = new Uri($"http://localhost:{_port}/"), Timeout = TimeSpan.FromSeconds(10) };

    private static async Task<JsonElement> JsonAsync(HttpClient web, string path) => JsonSerializer.Deserialize<JsonElement>(await web.GetStringAsync(path));

    private static async Task<IEnumerable<string?>> NoticesAsync(HttpClient web) =>
        (await JsonAsync(web, "notices.json")).GetProperty("notices").EnumerateArray().Select(notice => notice.GetProperty("title").GetString());

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
