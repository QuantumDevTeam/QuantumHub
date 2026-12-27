// #<UNRV>
using System.Text.Json;
using QuantumHub.Contracts.Bus;

namespace QuantumHub.Contracts.Ui;

/// <summary>Строка списка <see cref="Ui.Items"/>. Чего в ней нет, то и не показывается.</summary>
/// <param name="Id">Id строки, приходит обратно в событиях.</param>
/// <param name="Title">Название.</param>
public sealed record UiItem(string Id, string Title)
{
    /// <summary>Мелкая подпись под названием.</summary>
    public string? Detail { get; init; }
    /// <summary>Код символа Segoe Fluent Icons, например "E720".</summary>
    public string? Icon { get; init; }
    /// <summary>Короткий текст справа.</summary>
    public string? Badge { get; init; }
    /// <summary>Шкала уровня от 0 до 1.</summary>
    public double? Level { get; init; }
    /// <summary>Черта на шкале уровня от 0 до 1, например порог.</summary>
    public double? Mark { get; init; }
    /// <summary>Ползунок от 0 до 100. Сдвиг приходит событием "changed", его читает <see cref="UiItemValue.Parse"/>.</summary>
    public double? Value { get; init; }
    /// <summary>Отмечена ли строка галочкой.</summary>
    public bool Selected { get; init; }
    /// <summary>Можно ли нажать на строку. Нажатие приходит событием "click" с id строки в значении.</summary>
    public bool Clickable { get; init; }

    /// <summary>Превращает строки в значение ключа состояния.</summary>
    /// <param name="items">Строки сверху вниз.</param>
    public static string Format(IEnumerable<UiItem> items) => JsonSerializer.Serialize(items, HubPayload.JsonOptions);

    /// <summary>Читает строки обратно. Непонятное значение даёт пустой список.</summary>
    /// <param name="text">Значение ключа состояния.</param>
    public static IReadOnlyList<UiItem> Parse(string text)
    {
        if (text.Length == 0) return [];
        try
        {
            return JsonSerializer.Deserialize<List<UiItem>>(text, HubPayload.JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
