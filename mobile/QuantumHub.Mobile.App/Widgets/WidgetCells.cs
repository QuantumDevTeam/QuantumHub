// #<UNRV>
using System.Globalization;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Выбирает из пульта то, что годится для виджета. Там остаются простые частые действия, а списки и ввод текста открывают пульт в приложении.
/// </summary>
internal static class WidgetCells
{
    /// <summary>На сколько частей шкалы кнопки «−» и «+» сдвигают ползунок.</summary>
    private const int SliderSteps = 10;
    private const int MaxButtons = 4;

    /// <summary>Плитки виджета по порядку. Если плагин сам отметил нужные, берутся только они.</summary>
    /// <param name="tiles">Плитки пульта.</param>
    public static List<WidgetCell> From(IReadOnlyList<PanelTile> tiles)
    {
        var marked = tiles.Any(tile => tile.Widget == true);
        return tiles.Where(tile => marked ? tile.Widget == true : tile.Widget != false && IsSimple(tile)).Select(Cell).ToList();
    }

    /// <summary>Раскладывает плитки по строкам: половинные встают парами, лишние строки отбрасываются.</summary>
    /// <param name="cells">Плитки.</param>
    /// <param name="max">Сколько строк помещается.</param>
    public static List<List<WidgetCell>> Rows(IReadOnlyList<WidgetCell> cells, int max)
    {
        var rows = new List<List<WidgetCell>>();
        foreach (var cell in cells)
        {
            if (!cell.Wide && rows.Count > 0 && rows[^1] is [{ Wide: false }]) rows[^1].Add(cell);
            else rows.Add([cell]);
        }

        return rows.Take(max).ToList();
    }

    private static bool IsSimple(PanelTile tile) => tile.Kind is not ("header" or "input" or "choice" or "image");

    private static WidgetCell Cell(PanelTile tile)
    {
        var press = tile is { Enabled: true, Id.Length: > 0 };
        var cell = new WidgetCell(tile.Id, tile.Caption, tile.Value, tile.Tone, tile.Size == "full") { Image = tile.Image };
        return tile.Kind switch
        {
            "toggle" => cell with { Tone = tile.Checked ? "accent" : tile.Tone, CanPress = press, Press = tile.Checked ? "false" : "true" },
            "slider" => cell with { Wide = true, Buttons = press ? [Step(tile, -1), Step(tile, 1)] : [] },
            // Главное здесь название трека, исполнитель — подпись над ним.
            "media" => cell with { Wide = true, Caption = tile.Detail ?? string.Empty, Buttons = press ? Options(tile) : [] },
            "actions" => cell with { Wide = true, Buttons = press ? Options(tile) : [] },
            "progress" or "header" or "input" or "choice" or "image" => cell,
            // Незнакомый вид приложение тоже показывает кнопкой.
            _ => cell with { CanPress = press },
        };
    }

    private static List<WidgetButton> Options(PanelTile tile) =>
        (tile.Options ?? []).Take(MaxButtons).Select(option => new WidgetButton(option.Id, option.Title, option.Icon, option.Active)).ToList();

    private static WidgetButton Step(PanelTile tile, int direction)
    {
        var max = Math.Max(tile.Min, tile.Max);
        var value = Math.Clamp(tile.Number + direction * (max - tile.Min) / SliderSteps, tile.Min, max);
        return new WidgetButton(value.ToString(CultureInfo.InvariantCulture), direction < 0 ? "−" : "+");
    }
}
