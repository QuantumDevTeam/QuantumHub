// #<UNRV>
using System.Text.Json;
using QuantumHub.Contracts.Bus;

namespace QuantumHub.Contracts.Ui;

/// <summary>Новое положение ползунка в строке списка.</summary>
/// <param name="Id">Id строки.</param>
/// <param name="Value">Значение от 0 до 100.</param>
public sealed record UiItemValue(string Id, double Value)
{
    /// <summary>Текст для <c>UiEvent.Value</c>.</summary>
    public string Format() => JsonSerializer.Serialize(this, HubPayload.JsonOptions);

    /// <summary>Читает значение события "changed".</summary>
    /// <param name="text">Значение события.</param>
    /// <returns>Значение или <see langword="null"/>, если это что-то другое.</returns>
    public static UiItemValue? Parse(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<UiItemValue>(text, HubPayload.JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
