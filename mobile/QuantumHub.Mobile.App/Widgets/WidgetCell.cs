// #<UNRV>
namespace QuantumHub.Mobile.App;

/// <summary>Плитка виджета: упрощённая плитка пульта.</summary>
/// <param name="Tile">Id плитки пульта.</param>
/// <param name="Caption">Мелкая подпись сверху.</param>
/// <param name="Value">Крупная строка.</param>
/// <param name="Tone">normal, accent или danger.</param>
/// <param name="Wide">Занимает ли всю ширину.</param>
internal sealed record WidgetCell(string Tile, string Caption, string? Value, string Tone, bool Wide)
{
    /// <summary>Картинка слева.</summary>
    public string? Image { get; init; }
    /// <summary>Нажимается ли вся плитка. Иначе нажатие открывает пульт в приложении.</summary>
    public bool CanPress { get; init; }
    /// <summary>Что уйдёт на ПК, если нажать на всю плитку.</summary>
    public string? Press { get; init; }
    /// <summary>Кнопки справа.</summary>
    public IReadOnlyList<WidgetButton> Buttons { get; init; } = [];
}
