// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Gui.Rendering;

/// <summary>Список строк в одной карточке: устройства, микрофоны, участники.</summary>
internal sealed class ItemList
{
    private readonly StackPanel _panel = new();
    private readonly string _empty;
    private readonly Action<string> _click;
    private readonly Action<UiItemValue> _change;
    private List<UiItem> _items = [];
    private List<ItemRow> _rows = [];

    /// <summary>Создаёт пустой список.</summary>
    /// <param name="empty">Что написать, когда строк нет.</param>
    /// <param name="click">Нажали на строку: её id.</param>
    /// <param name="change">Сдвинули ползунок.</param>
    public ItemList(string empty, Action<string> click, Action<UiItemValue> change)
    {
        (_empty, _click, _change) = (empty, click, change);
        View = Fluent.Card(_panel, 0);
        View.Padding = new Thickness(4);
        Rebuild();
    }

    /// <summary>Сама карточка.</summary>
    public Border View { get; }

    /// <summary>Показывает новые строки.</summary>
    /// <param name="items">Строки сверху вниз.</param>
    public void Set(IReadOnlyList<UiItem> items)
    {
        var same = items.Select(ItemRow.Shape).SequenceEqual(_items.Select(ItemRow.Shape));
        _items = [.. items];
        if (!same) Rebuild();
        else foreach (var (row, item) in _rows.Zip(_items)) row.Update(item);
    }

    private void Rebuild()
    {
        _rows = _items.Select(item => new ItemRow(item, () => _click(item.Id), value => _change(new UiItemValue(item.Id, value)))).ToList();
        _panel.Children.Clear();
        foreach (var row in _rows) _panel.Children.Add(row.View);
        if (_rows.Count > 0) return;

        var empty = Fluent.Text(_empty, secondary: true);
        empty.Margin = new Thickness(12, 10, 12, 10);
        _panel.Children.Add(empty);
    }
}
