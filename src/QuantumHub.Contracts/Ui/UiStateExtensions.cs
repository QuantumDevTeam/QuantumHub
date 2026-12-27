// #<UNRV>
using QuantumHub.Contracts.Plugin;

namespace QuantumHub.Contracts.Ui;

/// <summary>Короткая запись состояния для составных узлов.</summary>
public static class UiStateExtensions
{
    /// <summary>Обновляет строку состояния <see cref="Ui.Status"/>.</summary>
    /// <param name="ui">Состояние интерфейса плагина.</param>
    /// <param name="key">Ключ строки.</param>
    /// <param name="level">Цвет, одно из значений <see cref="UiLevel"/>.</param>
    /// <param name="text">Главное.</param>
    /// <param name="detail">Подробность в той же строке.</param>
    public static void SetStatus(this IPluginUiState ui, string key, string level, string text, string detail = "")
    {
        ui.Set(key + ".level", level);
        ui.Set(key + ".detail", detail);
        ui.Set(key, text);
    }

    /// <summary>Обновляет список <see cref="Ui.Items"/>.</summary>
    /// <param name="ui">Состояние интерфейса плагина.</param>
    /// <param name="key">Ключ списка.</param>
    /// <param name="items">Строки сверху вниз.</param>
    public static void SetItems(this IPluginUiState ui, string key, IEnumerable<UiItem> items) => ui.Set(key, UiItem.Format(items));
}
