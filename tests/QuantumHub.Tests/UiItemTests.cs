// #<UNRV>
using QuantumHub.Contracts.Ui;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Списки страниц: как строки доходят до окна и обратно.</summary>
public sealed class UiItemTests
{
    [Fact]
    public void Rows_survive_the_way_to_the_window()
    {
        UiItem[] rows = [new("a", "Имя") { Level = 0.25, Mark = 0.1, Selected = true }, new("b", "B") { Value = 40, Clickable = true }];

        Assert.Equal(rows, UiItem.Parse(UiItem.Format(rows)));
        Assert.Empty(UiItem.Parse(""));
        Assert.Empty(UiItem.Parse("not json"));
    }

    [Fact]
    public void A_slider_value_survives_the_way_back()
    {
        var value = new UiItemValue("chrome", 55.5);

        Assert.Equal(value, UiItemValue.Parse(value.Format()));
        Assert.Null(UiItemValue.Parse("55"));
    }
}
