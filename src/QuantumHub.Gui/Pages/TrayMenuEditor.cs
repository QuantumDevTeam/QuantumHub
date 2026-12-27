// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;
using QuantumHub.Gui.Services;

namespace QuantumHub.Gui.Pages;

/// <summary>Какие пункты плагинов показывать в меню трея и в каком порядке.</summary>
internal sealed class TrayMenuEditor
{
    private readonly ListView _list = new()
    {
        SelectionMode = ListViewSelectionMode.None,
        CanReorderItems = true,
        CanDragItems = true,
        AllowDrop = true,
    };

    private readonly TextBlock _empty = Fluent.Caption(Loc.T("Пунктов нет: ни один работающий плагин их не добавляет.", "No items: no running plugin adds any."));

    /// <summary>Создаёт редактор.</summary>
    public TrayMenuEditor()
    {
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(Fluent.Caption(Loc.T("Правый щелчок по значку. Порядок меняется перетаскиванием, пункты одного плагина показываются вместе.",
            "Right-click the icon. Drag to reorder; items of one plugin are shown together.")));
        content.Children.Add(_empty);
        content.Children.Add(_list);
        View = content;
        _list.DragItemsCompleted += (_, _) => SaveOrder();
    }

    /// <summary>Элемент для страницы.</summary>
    public UIElement View { get; }

    /// <summary>Показывает пункты.</summary>
    /// <param name="menu">Ответ хаба.</param>
    public void Show(TrayMenu menu)
    {
        _list.Items.Clear();
        foreach (var item in TrayLayout.Order(menu.Items, GuiSettings.Current)) _list.Items.Add(Row(item));
        _empty.Visibility = menu.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static ListViewItem Row(TrayMenuItem item)
    {
        var key = TrayLayout.Key(item);
        var title = $"{item.PluginName}: {item.Title}";
        var toggle = new ToggleSwitch
        {
            IsOn = !GuiSettings.Current.TrayHidden.Contains(key),
            OnContent = string.Empty,
            OffContent = string.Empty,
            MinWidth = 0,
        };
        AutomationProperties.SetName(toggle, title);
        toggle.Toggled += (_, _) => GuiSettings.Note(settings => settings with
        {
            TrayHidden = toggle.IsOn ? [.. settings.TrayHidden.Where(hidden => hidden != key)] : [.. settings.TrayHidden.Append(key).Distinct()],
        });

        var text = Fluent.Text(title);
        text.VerticalAlignment = VerticalAlignment.Center;
        var row = new ListViewItem
        {
            Tag = key,
            Content = Fluent.Columns((text, Fluent.Star), (toggle, Fluent.Auto)),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(row, title);
        return row;
    }

    private void SaveOrder()
    {
        var shown = _list.Items.OfType<ListViewItem>().Select(row => (string)row.Tag).ToList();
        GuiSettings.Note(settings => settings with { TrayOrder = TrayLayout.Merge(settings.TrayOrder, shown) });
    }
}
