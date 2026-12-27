// #<UNRV>
using System.Text.Json;
using QuantumHub.Mobile.App;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Plugin.Mobile;
using QuantumHub.Plugin.MobileAudio;
using QuantumHub.Plugin.MobileMusic;
using QuantumHub.Plugin.MobilePresence;
using Xunit;
using PcTile = QuantumHub.Contracts.Mobile.PanelTile;

namespace QuantumHub.Tests;

/// <summary>Что из пульта попадает в виджет на рабочем столе телефона.</summary>
public sealed class PhoneWidgetTests
{
    private static readonly PanelTile Plain = new("a", "A", "1", null);

    [Fact]
    public void Lists_and_inputs_stay_in_the_app()
    {
        var cells = WidgetCells.From([Plain with { Kind = "header" }, Plain with { Kind = "input" }, Plain with { Kind = "choice" }, Plain with { Kind = "image" }, Plain, Plain with { Id = "b", Widget = false }]);

        Assert.Equal("a", Assert.Single(cells).Tile);
    }

    [Fact]
    public void Marked_tiles_push_out_the_rest_and_a_marked_list_only_opens_the_app()
    {
        var cells = WidgetCells.From([Plain, Plain with { Id = "list", Kind = "choice", Widget = true }, Plain with { Id = "on", Kind = "toggle", Checked = true, Widget = true }]);

        Assert.Equal(["list", "on"], cells.Select(cell => cell.Tile));
        Assert.False(cells[0].CanPress);
        Assert.Equal((true, "false", "accent"), (cells[1].CanPress, cells[1].Press, cells[1].Tone));
    }

    [Theory]
    [InlineData(50, "40", "60")]
    [InlineData(3, "0", "13")]
    [InlineData(100, "90", "100")]
    public void A_slider_becomes_two_buttons_within_the_scale(double number, string less, string more)
    {
        var cell = Assert.Single(WidgetCells.From([Plain with { Kind = "slider", Number = number }]));

        Assert.Equal([less, more], cell.Buttons.Select(button => button.Value));
        Assert.True(cell.Wide);
    }

    [Fact]
    public void A_disabled_or_nameless_tile_cannot_be_pressed()
    {
        var cells = WidgetCells.From([Plain with { Enabled = false }, Plain with { Id = "" }, Plain with { Kind = "slider", Enabled = false }]);

        Assert.All(cells, cell => Assert.False(cell.CanPress));
        Assert.Empty(cells[2].Buttons);
    }

    [Fact]
    public void Halves_stand_in_pairs_and_extra_rows_are_dropped()
    {
        var half = new WidgetCell("h", "", "", "normal", false);
        var full = half with { Wide = true };

        Assert.Equal([2, 1, 1], WidgetCells.Rows([half, half, half, full], 6).Select(row => row.Count));
        Assert.Equal(2, WidgetCells.Rows([full, half, half, half, full], 2).Count);
    }

    [Fact]
    public void Ready_panels_give_simple_widgets()
    {
        var sound = Phone(MobileAudioPlugin.Tiles(new AudioState(new(0.67, true, true), [new("spotify", 0.5)], new([], []), new(null, null))));
        Assert.Equal(["volume", "sound"], sound.Select(cell => cell.Tile));
        Assert.Equal(["57", "77"], sound[0].Buttons.Select(button => button.Value));

        var presence = Phone(MobilePresencePlugin.Tiles(new PresenceState(true, new("DND"), []), [new("eat", "Ем", true), new("away", "Отошёл", false)]));
        Assert.Equal(["", "manual:eat", "manual:away"], presence.Select(cell => cell.Tile));

        var music = Assert.Single(Phone([MobileMusicPlugin.Tile(new Track("Song", "Band", "Album", "playing", 12, 200, true))]));
        Assert.Equal(("Band", "Song"), (music.Caption, music.Value));
        Assert.Equal(["previous", "toggle", "next"], music.Buttons.Select(button => button.Value));
    }

    [Fact]
    public void The_phone_reads_the_list_of_panels()
    {
        var sent = JsonSerializer.Serialize(new[] { new PanelInfo("qh.mobile.music", "music", "Музыка", "icons:music/note", 20) }, LinkJson.Options);

        Assert.Equal(new WidgetPanel("qh.mobile.music", "music", "Музыка", "icons:music/note"), Assert.Single(JsonSerializer.Deserialize<List<WidgetPanel>>(sent, LinkJson.Options)!));
    }

    /// <summary>Плитки ПК такими, какими их получит телефон.</summary>
    private static List<WidgetCell> Phone(IReadOnlyList<PcTile> tiles) =>
        WidgetCells.From(JsonSerializer.Deserialize<List<PanelTile>>(JsonSerializer.Serialize(tiles, LinkJson.Options), LinkJson.Options)!);
}
