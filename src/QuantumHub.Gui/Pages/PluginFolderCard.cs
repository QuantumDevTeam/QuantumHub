// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using QuantumHub.Contracts.Ui;
using QuantumHub.Gui.Services;
using Windows.ApplicationModel.DataTransfer;

namespace QuantumHub.Gui.Pages;

/// <summary>Папка на странице «Плагины»: раскрывается и принимает карточки плагинов, которые на неё бросили.</summary>
internal sealed class PluginFolderCard
{
    /// <summary>Формат данных перетаскивания: по нему плагин отличается от файла из проводника.</summary>
    private const string DragFormat = "QuantumHub.PluginId";

    private readonly Expander _expander;

    /// <summary>Создаёт папку.</summary>
    /// <param name="hub">Связь с хабом.</param>
    /// <param name="folder">Папка.</param>
    /// <param name="cards">Карточки её плагинов.</param>
    public PluginFolderCard(HubConnection hub, PluginFolder folder, IReadOnlyList<UIElement> cards)
    {
        Name = folder.Name;
        var content = new StackPanel { Spacing = 8 };
        foreach (var card in cards) content.Children.Add(card);
        if (cards.Count == 0) content.Children.Add(Fluent.Caption(Loc.T("Пусто. Перетащи сюда плагин.", "Empty. Drag a plugin here.")));

        var name = Fluent.Text(folder.Name, "BodyStrongTextBlockStyle");
        var count = Fluent.Caption(cards.Count.ToString(System.Globalization.CultureInfo.CurrentCulture));
        count.VerticalAlignment = VerticalAlignment.Center;
        _expander = new Expander
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsExpanded = folder.Open,
            Content = content,
        };
        var more = new Button { Content = Fluent.Icon("\uE712"), Flyout = FolderMenu.ForFolder(_expander, hub, folder.Name) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more, Loc.T($"Папка {folder.Name}", $"Folder {folder.Name}"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_expander, folder.Name);
        var header = Fluent.Columns((new HubIcon(hub, folder.Icon, string.Empty, "\uE8B7", 24), Fluent.Auto), (name, Fluent.Auto), (count, Fluent.Star), (more, Fluent.Auto));
        header.Padding = new Thickness(0, 8, 0, 8);
        name.VerticalAlignment = VerticalAlignment.Center;
        _expander.Header = header;
        _expander.ContextFlyout = FolderMenu.ForFolder(_expander, hub, folder.Name);
        _expander.Expanding += (_, _) => Remember(true);
        _expander.Collapsed += (_, _) => Remember(false);
        AcceptPlugins(_expander, folder.Name);
    }

    /// <summary>Название папки.</summary>
    public string Name { get; }

    /// <summary>Элемент для страницы.</summary>
    public UIElement View => _expander;

    /// <summary>Раскрывает или сворачивает, если это сделали в другом месте.</summary>
    /// <param name="open">Раскрыть.</param>
    public void SetOpen(bool open)
    {
        if (_expander.IsExpanded != open) _expander.IsExpanded = open;
    }

    /// <summary>Разрешает тащить карточку плагина.</summary>
    /// <param name="card">Карточка.</param>
    /// <param name="plugin">Id плагина.</param>
    public static void MakeDraggable(UIElement card, string plugin)
    {
        card.CanDrag = true;
        card.DragStarting += (_, args) =>
        {
            args.Data.SetData(DragFormat, plugin);
            args.Data.RequestedOperation = DataPackageOperation.Move;
        };
    }

    /// <summary>Принимает плагины, которые бросили на элемент.</summary>
    /// <param name="target">Элемент.</param>
    /// <param name="folder">В какую папку класть. Null значит в общий список.</param>
    public static void AcceptPlugins(UIElement target, string? folder)
    {
        target.AllowDrop = true;
        target.DragOver += (_, args) =>
        {
            if (!args.DataView.Contains(DragFormat)) return;
            args.Handled = true;
            args.AcceptedOperation = DataPackageOperation.Move;
            args.DragUIOverride.Caption = folder ?? Loc.T("Без папки", "No folder");
        };
        target.Drop += async (_, args) =>
        {
            if (!args.DataView.Contains(DragFormat)) return;
            args.Handled = true;
            if (await args.DataView.GetDataAsync(DragFormat) is string plugin)
                FolderMenu.Change(folders => PluginFolders.Move(folders, plugin, folder));
        };
    }

    private void Remember(bool open)
    {
        if (GuiSettings.Current.PluginFolders.FirstOrDefault(folder => folder.Name == Name) is { } folder && folder.Open != open)
            FolderMenu.Change(folders => PluginFolders.SetOpen(folders, Name, open));
    }
}
