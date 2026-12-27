// #<UNRV>
using System.Globalization;

namespace QuantumHub.Contracts.Mobile;

/// <summary>Нажатие на плитку: тело panel.press.</summary>
/// <param name="Id">Id пульта.</param>
/// <param name="Tile">Id плитки.</param>
/// <param name="Value">Новое значение: "true" или "false", число, id варианта, текст. У обычной кнопки пусто.</param>
/// <param name="Device">Id телефона.</param>
public sealed record PanelPress(string Id, string Tile, string? Value = null, string? Device = null)
{
    /// <summary>Включили ли переключатель.</summary>
    public bool IsOn => Value == "true";
    /// <summary>Число ползунка или <see langword="null"/>, если пришло не число.</summary>
    public double? Number => double.TryParse(Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;
}
