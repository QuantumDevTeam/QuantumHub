// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Core.Plugins;
using QuantumHub.Gui.Services;
using Xunit;
using static QuantumHub.Tests.TestHub;

namespace QuantumHub.Tests;

/// <summary>Меню трея: манифест, сборка в хабе и раскладка по вкусу пользователя.</summary>
public sealed class TrayTests
{
    [Theory]
    [InlineData("""{ "type": "toggle", "id": "a", "title": "A", "bind": "config:missing" }""")]
    [InlineData("""{ "type": "toggle", "id": "a", "title": "A", "bind": "config:number" }""")]
    [InlineData("""{ "type": "toggle", "id": "a", "title": "A" }""")]
    [InlineData("""{ "type": "button", "id": "a" }""")]
    [InlineData("""{ "type": "button", "title": "A" }""")]
    [InlineData("""{ "type": "button", "id": "a", "title": "A" }, { "type": "list", "id": "a", "title": "B" }""")]
    public void A_broken_tray_item_is_rejected(string items) => Assert.Throws<InvalidDataException>(() => Parse(items));

    [Fact]
    public void A_tray_item_of_an_unknown_type_does_not_break_the_plugin() =>
        Assert.Single(Parse("""{ "type": "hologram", "id": "a", "title": "A" }""").Tray);

    [Fact]
    public void Tray_titles_are_translated()
    {
        var manifest = Parse("""{ "type": "button", "id": "a", "title": "Кнопка" }""");
        manifest.Locales["en"] = new ManifestLocale { Tray = { ["a"] = "Button" } };

        Assert.Equal("Button", ManifestLocalizer.Apply(manifest, "en").Tray[0].Title);
        Assert.Equal("Кнопка", ManifestLocalizer.Apply(manifest, "ru").Tray[0].Title);
    }

    [Fact]
    public async Task The_hub_builds_the_menu_and_runs_its_items()
    {
        await using var hub = await StartAsync(0, Window, Presence);
        await using var client = await hub.ConnectAsync();

        Assert.True(Assert.Single((await ItemAsync(client, "enabled")).Entries).Checked);
        Assert.Empty((await ItemAsync(client, "manual")).Entries);

        await client.CallAsync("cap:user.presence", "statuses.set", HubPayload.Json(new[]
        {
            new { id = "away", label = "Отошёл", color = "#FFFFFF", manual = true },
        }));
        var entry = Assert.Single((await ItemAsync(client, "manual")).Entries);
        Assert.Equal(("away", "Отошёл", true, false), (entry.Id, entry.Title, entry.Checkable, entry.Checked));

        await RunAsync(client, "manual", "away", true);
        await RunAsync(client, "enabled", "enabled", false);

        Assert.True(Assert.Single((await ItemAsync(client, "manual")).Entries).Checked);
        Assert.False(Assert.Single((await ItemAsync(client, "enabled")).Entries).Checked);
        var error = await Assert.ThrowsAsync<HubCallException>(() => RunAsync(client, "statuses.set", "x", true));
        Assert.Equal(StatusCode.NotFound, error.Status);
    }

    [Fact]
    public void The_menu_follows_the_order_and_hides_what_the_user_hid()
    {
        TrayMenuItem[] items = [Item("a", "1"), Item("a", "2"), Item("b", "1"), Item("c", "empty", entries: 0), Item("d", "new")];
        var settings = new GuiSettings { TrayOrder = ["b/1", "a/2", "a/1"], TrayHidden = ["a/1"] };

        var sections = TrayLayout.Sections(items, settings);

        Assert.Equal(["b", "a", "d"], sections.Select(section => section.Title));
        Assert.Equal(["2"], sections[1].Items.Select(item => item.ItemId));
    }

    [Theory]
    [InlineData("a,b,c", "c,a", "c,b,a")]
    [InlineData("", "b,a", "b,a")]
    [InlineData("a", "b,a", "b,a")]
    public void Items_of_stopped_plugins_keep_their_places(string saved, string shown, string expected) =>
        Assert.Equal(Split(expected), TrayLayout.Merge(Split(saved), Split(shown)));

    private static string[] Split(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static TrayMenuItem Item(string plugin, string id, int entries = 1)
    {
        var item = new TrayMenuItem { PluginId = plugin, PluginName = plugin, ItemId = id };
        for (var i = 0; i < entries; i++) item.Entries.Add(new TrayEntry { Id = id, Title = id });
        return item;
    }

    private static PluginManifest Parse(string items) => ManifestReader.Parse($$"""
        {
          "id": "a", "version": "1.0.0", "tray": [ {{items}} ],
          "settings": [ { "key": "on", "type": "bool" }, { "key": "number", "type": "number" } ]
        }
        """);

    private static async Task<TrayMenuItem> ItemAsync(IHubBus bus, string id) =>
        (await bus.CallAsync<TrayMenu>("hub", "hub.tray.get", new PluginRef())).Items.Single(item => item.PluginId == Presence && item.ItemId == id);

    private static async Task RunAsync(IHubBus bus, string item, string entry, bool on) => await bus.CallAsync("hub", "hub.tray.run",
        HubPayload.Proto(new TrayRunRequest { PluginId = Presence, ItemId = item, EntryId = entry, Checked = on }));
}
