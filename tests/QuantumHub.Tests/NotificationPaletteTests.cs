// #<UNRV>
using QuantumHub.Notifier;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Цвета уведомления.</summary>
public sealed class NotificationPaletteTests
{
    [Fact]
    public void A_cover_gives_a_dark_background_and_its_brightest_color_for_the_border()
    {
        // Две серые точки и одна красная: синий, зелёный, красный, прозрачность.
        var palette = NotificationPalette.FromPixels([90, 90, 90, 255, 90, 90, 90, 255, 0, 0, 240, 255]);

        Assert.True(palette.Back.R > palette.Back.G && palette.Back.R < 60);
        Assert.Equal((240, 0, 0), (palette.Border.R, palette.Border.G, palette.Border.B));
        Assert.Equal(255, palette.Text.R);
    }

    [Fact]
    public void A_gray_cover_still_gets_a_visible_border()
    {
        var palette = NotificationPalette.FromPixels([40, 40, 40, 255, 60, 60, 60, 255]);

        Assert.Equal(130, palette.Border.R);
    }

    [Fact]
    public void The_text_stays_readable_on_any_custom_color()
    {
        Assert.Equal(255, NotificationPalette.FromHex("#102040").Text.R);
        Assert.True(NotificationPalette.FromHex("fff0a0").Text.R < 60);
        Assert.Equal(0x20, NotificationPalette.FromHex(" #102040 ").Back.G);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("red")]
    [InlineData("#12345")]
    public void A_wrong_color_falls_back_to_the_usual_look(string? color) => Assert.Equal(NotificationPalette.Dark, NotificationPalette.FromHex(color));

    [Fact]
    public void An_empty_picture_falls_back_to_the_usual_look() => Assert.Equal(NotificationPalette.Dark, NotificationPalette.FromPixels([]));
}
