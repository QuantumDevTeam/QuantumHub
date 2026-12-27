// #<UNRV>
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Mobile;
using QuantumHub.Contracts.Proto;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;
using QuantumHub.Plugin.Mobile;
using QuantumHub.Plugin.MobileAudio;
using QuantumHub.Plugin.MobileChatbox;
using QuantumHub.Plugin.MobileMusic;
using QuantumHub.Plugin.MobilePresence;
using QuantumHub.Plugin.MobileVr;
using Xunit;
using PhoneModel = QuantumHub.Mobile.App.PanelModel;
using ShownNotice = QuantumHub.Mobile.App.PhoneNotice;

namespace QuantumHub.Tests;

/// <summary>Пульты и уведомления на телефоне: настоящий хаб и связь, а плееры и устройства играет тестовый клиент.</summary>
public sealed class PhonePluginTests
{
    private const string DeviceId = "phone-0002-test";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly DeviceInfo Phone = new() { Name = "Test phone", Model = "Pixel Test", Os = "Android 15", Features = { "notices" } };

    [Fact]
    public async Task Music_reaches_the_phone_as_a_panel_and_a_player()
    {
        await using var test = await TestHub.StartAsync(null, TestHub.Mobile, TestHub.Icons);
        await using var client = await test.ConnectAsync();
        await using var player = await test.ConnectAsync("test.player", provides: [new Capability { Name = "media.player", Version = "1.1.0" }]);
        Track? track = new("Song", "Band", "Album", "playing", 12, 200, true, "c1");
        var commands = new BlockingCollection<string>();
        player.Handle("player.current", (_, _) => ValueTask.FromResult(HubPayload.Json(track)));
        player.Handle("player.thumbnail", (_, _) => ValueTask.FromResult(HubPayload.Bytes(new byte[] { 1, 2, 3 })));
        player.Handle("player.control", (request, _) =>
        {
            commands.Add(request.Payload.AsText());
            return ValueTask.FromResult(HubPayload.Empty);
        });
        await InstallAsync(client, TestHub.MobileMusic);
        await Task.Delay(1500);

        // Телефон подключился позже музыки и всё равно видит плеер, причём с временем на сейчас, а не на начало трека.
        await using var phone = await PhoneAsync(client);
        var (owner, notice) = await phone.NextAsync();
        Assert.Equal((TestHub.MobileMusic, "Song", "Band", true), (owner, notice!.Title, notice.Text, notice.Ongoing));
        Assert.InRange(notice.Media!.PositionSec, 13.4, 60);
        Assert.Equal((200, true), (notice.Media.DurationSec, notice.Media.Playing));
        Assert.Equal([1, 2, 3], Convert.FromBase64String(notice.ImageBase64!));

        await phone.PressAsync(owner, notice.Id, "pause");
        Assert.Equal("toggle", Take(commands));
        // Трек уже играет: запоздалое «играть» не должно его остановить.
        await phone.PressAsync(owner, notice.Id, "play");
        await phone.PressAsync(owner, notice.Id, "next");
        Assert.Equal("next", Take(commands));

        var tile = Assert.Single((await phone.PanelAsync(owner, "music")).Tiles);
        Assert.Equal(("media", "Song", "Band", 200d, true), (tile.Kind, tile.Value, tile.Detail, tile.DurationSec, tile.Playing));
        Assert.Equal(["previous", "toggle", "next"], tile.Options!.Select(option => option.Id));
        Assert.Equal([1, 2, 3], (await phone.ImageAsync(owner, "music", tile.Image!)).Data.ToArray());
        Assert.True((await phone.ImageAsync(owner, "music", "cover/other")).IsEmpty);
        // Иконка пульта берётся из общего хранилища.
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], (await phone.ImageAsync(owner, "music", "icons:music/note")).Data.ToArray()[..4]);

        await phone.Link.CallAsync("panel.press", LinkPayload.Json(new { owner, id = "music", tile = "player", value = "previous" }));
        Assert.Equal("previous", Take(commands));

        // Плеер закрыли: уведомление уходит само.
        track = null;
        await player.PublishAsync("media.player.changed");
        Assert.Null((await phone.NextAsync(shown => shown is null)).Notice);
    }

    [Fact]
    public async Task A_disabled_plugin_takes_its_notice_and_panel_away()
    {
        await using var test = await TestHub.StartAsync(null, TestHub.Mobile);
        await using var client = await test.ConnectAsync();
        await using var player = await test.ConnectAsync("test.player", provides: [new Capability { Name = "media.player", Version = "1.1.0" }]);
        player.Handle("player.current", (_, _) => ValueTask.FromResult(HubPayload.Json(new Track("Song", "Band", string.Empty, "paused", 0, 0, false))));
        await InstallAsync(client, TestHub.MobileMusic);
        await using var phone = await PhoneAsync(client);
        await phone.NextAsync();

        await client.CallAsync("hub", "hub.plugins.enable", HubPayload.Proto(new SetEnabledRequest { Id = TestHub.MobileMusic, Enabled = false }));

        Assert.Null((await phone.NextAsync(shown => shown is null)).Notice);
        Assert.Empty((await phone.Link.CallAsync("panels.list")).AsJson<List<JsonElement>>()!);
    }

    [Fact]
    public async Task The_phone_core_can_be_updated_after_talking_to_a_phone()
    {
        await using var test = await TestHub.StartAsync(null, TestHub.Mobile);
        await using var client = await test.ConnectAsync();
        await using var player = await test.ConnectAsync("test.player", provides: [new Capability { Name = "media.player", Version = "1.1.0" }]);
        player.Handle("player.current", (_, _) => ValueTask.FromResult(HubPayload.Json(new Track("Song", "Band", string.Empty, "playing", 0, 200, false))));
        await InstallAsync(client, TestHub.MobileMusic);
        await using var phone = await PhoneAsync(client);
        var (owner, _) = await phone.NextAsync();
        await phone.PanelAsync(owner, "music");
        await phone.Link.CallAsync("panels.list");
        await client.CallAsync("cap:mobile.link", "mobile.devices");

        // Папку с занятыми файлами Windows не отдаст: обновление пройдёт, только если старый код выгрузился.
        // Несколько раз: опоздавшее прощание с телефоном мешало выгрузке не всегда.
        for (var i = 0; i < 4; i++) await InstallAsync(client, TestHub.Mobile);
    }

    [Fact]
    public async Task Pc_notifications_follow_the_user_who_left()
    {
        await using var test = await TestHub.StartAsync(null, TestHub.Mobile);
        await using var client = await test.ConnectAsync();
        await using var fake = await test.ConnectAsync("test.pc", provides:
            [new Capability { Name = "ui.notifications", Version = "1.1.0" }, new Capability { Name = "user.activity", Version = "1.2.0" }]);
        var away = false;
        var clicks = new BlockingCollection<string>();
        fake.Handle("idle.get", (_, _) => ValueTask.FromResult(HubPayload.Json(new { isIdle = away })));
        fake.Handle("notify.show", (_, _) => ValueTask.FromResult(HubPayload.Empty));
        fake.Handle("notify.hide", (_, _) => ValueTask.FromResult(HubPayload.Empty));
        fake.Handle("notify.action", (request, _) =>
        {
            clicks.Add(request.Payload.AsText());
            return ValueTask.FromResult(HubPayload.Empty);
        });
        await InstallAsync(client, TestHub.MobileNotify);
        await using var phone = await PhoneAsync(client);

        await PublishAsync("at the pc", "acme.mail");
        await Task.Delay(300);
        away = true;
        await PublishAsync("music", "qh.music");
        await PublishAsync("mail", "acme.mail");

        // Первое пришло, пока пользователь был на месте, второе от плагина из списка исключений.
        var (owner, notice) = await phone.NextAsync();
        Assert.Equal("mail", notice!.Title);
        await phone.PressAsync(owner, notice.Id, notice.Actions![0].Id);
        Assert.Equal("""{"key":"k-mail","action":"read"}""", Take(clicks));

        await fake.PublishAsync("notify.hide", HubPayload.Json(new { key = "k-mail" }));
        Assert.Null((await phone.NextAsync(shown => shown is null)).Notice);

        ValueTask PublishAsync(string title, string source) => fake.PublishAsync("notify.display", HubPayload.Json(new
        {
            request = new { key = "k-" + title, title, subtitle = "text", actions = new[] { new { id = "read", label = "Read" } } }, source,
        }));
    }

    [Fact]
    public void The_app_understands_every_field_of_the_contracts()
    {
        // Имена полей общие, а записи разные: забытое в приложении поле молча пропало бы.
        Same<PanelTile, QuantumHub.Mobile.App.PanelTile>();
        Same<PanelOption, QuantumHub.Mobile.App.PanelOption>();
        Same<PanelModel, PhoneModel>();
        Same<PhoneNoticeAction, QuantumHub.Mobile.App.PhoneNoticeAction>();
        Same<PhoneNoticeMedia, QuantumHub.Mobile.App.PhoneNoticeMedia>();
        // Телефон выбирает ядро, самому телефону это поле не нужно.
        Same<PhoneNotice, ShownNotice>("Device");

        static void Same<TPc, TPhone>(params string[] except) =>
            Assert.Equal(typeof(TPc).GetProperties().Select(property => property.Name).Except(except).Order(), typeof(TPhone).GetProperties().Select(property => property.Name).Order());
    }

    [Fact]
    public void Sound_panel_shows_sliders_and_the_chosen_devices()
    {
        AudioState.Device speakers = new("s", "Speakers"), headset = new("h", "Headset");
        var tiles = MobileAudioPlugin.Tiles(new AudioState(new(0.67, true, true), [new("spotify", 0.5), new("Discord", 1), new("spotify", 0.1)], new([speakers, headset], []), new(headset, null)));

        Assert.Equal(["volume", "sound", "output", "input", "", "app:Discord", "app:spotify"], tiles.Select(tile => tile.Id));
        Assert.Equal((67d, "67%", "slider"), (tiles[0].Number, tiles[0].Value, tiles[0].Kind));
        Assert.False(tiles[1].Checked);
        Assert.Equal("h", tiles[2].Options!.Single(option => option.Active).Id);
        Assert.False(tiles[3].Enabled);
        Assert.Equal(2, MobileAudioPlugin.Tiles(new AudioState(new(0, false, false), [], new([], []), new(null, null))).Count);
    }

    [Fact]
    public void Other_panels_reflect_the_state()
    {
        var chat = MobileChatboxPlugin.Tiles(new ChatboxState(false, true, "AFK", ["AFK", "Busy"], "12:00"));
        Assert.False(chat.Single(tile => tile.Id == "chat").Enabled);
        Assert.True(chat.Single(tile => tile.Id == "sending").Checked);
        Assert.Equal("AFK", chat.Single(tile => tile.Id == "status").Options!.Single(option => option.Active).Id);

        var presence = MobilePresencePlugin.Tiles(new PresenceState(true, new("DND"), [new("VR")]), [new("eat", "Ем", true)]);
        Assert.Equal(("DND", "VR", "accent"), (presence[0].Value, presence[0].Detail, presence[0].Tone));
        Assert.Equal(("manual:eat", "Ем", "accent"), (presence[^1].Id, presence[^1].Value, presence[^1].Tone));

        var vr = MobileVrPlugin.Tiles(new VrState(true, "Pico", true, "ok"), null);
        Assert.Equal("headset", vr[1].Options!.Single(option => option.Active).Id);
        Assert.Equal(2, vr.Count);
        Assert.True(MobileVrPlugin.Tiles(new VrState(false, "Pico", false, "ok"), new(true, "on"))[2].Checked);
    }

    [Theory]
    [InlineData("50.5", 50.5)]
    [InlineData("NaN", null)]
    [InlineData("много", null)]
    [InlineData(null, null)]
    public void A_slider_value_is_a_number_or_nothing(string? value, double? number) => Assert.Equal(number, new PanelPress("p", "t", value).Number);

    private static string Take(BlockingCollection<string> items) => items.TryTake(out var item, Limit) ? item : throw new TimeoutException();

    private static async Task InstallAsync(HubClient client, string plugin)
    {
        var info = await client.CallAsync<PluginInfo>("hub", "hub.plugins.install", new InstallRequest { Path = TestHub.BuildOutput(plugin) });
        Assert.Equal((PluginState.Running, string.Empty), (info.State, info.Error));
    }

    /// <summary>Сопрягает телефон с хабом и ждёт уведомлений.</summary>
    private static async Task<TestPhone> PhoneAsync(HubClient client)
    {
        await SetAsync("discovery", "false");
        await SetAsync("port", FreePort().ToString());
        MobileStatus? status = null;
        for (var i = 0; i < 50 && status?.Port is null or 0 or LinkDiscovery.DefaultPort; i++)
        {
            await Task.Delay(100);
            status = (await client.CallAsync("cap:mobile.link", "mobile.status")).AsJson<MobileStatus>();
        }

        var pairing = PhoneLink.PairAsync("127.0.0.1", status!.Port, DeviceId, Phone, _ => { }, CancellationToken.None);
        while (!pairing.IsCompleted)
        {
            await client.CallAsync("hub", "hub.ui.event", HubPayload.Proto(new UiEvent { PluginId = TestHub.Mobile, PageId = "main", NodeId = "pair.accept", Event = "click" }));
            await Task.WhenAny(pairing, Task.Delay(100));
        }

        var notices = new BlockingCollection<(string, ShownNotice?)>();
        var (link, _) = await PhoneLink.OpenAsync(await pairing, DeviceId, Phone, l => l.EventReceived += (topic, payload) =>
        {
            if (topic is not ("notice.show" or "notice.hide")) return;
            var body = payload.AsJson<JsonElement>();
            notices.Add((body.GetProperty("owner").GetString()!, topic == "notice.show" ? body.GetProperty("notice").Deserialize<ShownNotice>(LinkJson.Options) : null));
        }, CancellationToken.None);
        return new TestPhone(link, notices);

        Task SetAsync(string key, string json) =>
            client.CallAsync("hub", "hub.config.set", HubPayload.Proto(new ConfigSetRequest { PluginId = TestHub.Mobile, Key = key, Json = json })).AsTask();
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Телефон: та же библиотека связи, что в приложении.</summary>
    private sealed class TestPhone(LinkConnection link, BlockingCollection<(string Owner, ShownNotice? Notice)> notices) : IAsyncDisposable
    {
        public LinkConnection Link => link;

        public async Task<(string Owner, ShownNotice? Notice)> NextAsync(Func<ShownNotice?, bool>? fits = null) => await Task.Run(() =>
        {
            while (notices.TryTake(out var next, Limit))
            {
                if (fits?.Invoke(next.Notice) ?? true) return next;
            }

            throw new TimeoutException();
        });

        public Task PressAsync(string owner, string id, string action) => link.CallAsync("notice.press", LinkPayload.Json(new { owner, id, action }));

        public async Task<PhoneModel> PanelAsync(string owner, string id) => (await link.CallAsync("panel.get", LinkPayload.Json(new { owner, id }))).AsJson<PhoneModel>()!;

        public Task<LinkPayload> ImageAsync(string owner, string id, string name) => link.CallAsync("panel.image", LinkPayload.Json(new { owner, id, name }));

        public ValueTask DisposeAsync() => link.DisposeAsync();
    }
}
