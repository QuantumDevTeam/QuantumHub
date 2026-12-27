// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;
using QuantumHub.Gui.Services;

namespace QuantumHub.Gui;

/// <summary>Команды папок плагинов: одни и те же в меню слева и на странице «Плагины».</summary>
internal static class FolderMenu
{
    /// <summary>Наибольшая длина названия: длиннее не поместится в меню.</summary>
    private const int MaxName = 40;

    /// <summary>Меняет папки и сохраняет их. Меню и страница узнают об этом из <see cref="GuiSettings.Changed"/>.</summary>
    /// <param name="change">Что поменять.</param>
    public static void Change(Func<PluginFolder[], PluginFolder[]> change) =>
        GuiSettings.Update(settings => settings with { PluginFolders = change(settings.PluginFolders) });

    /// <summary>Меню общего списка: новая папка и раскладка.</summary>
    /// <param name="owner">Элемент окна, над которым показывать диалог.</param>
    /// <param name="plugins">Манифесты установленных плагинов.</param>
    public static MenuFlyout ForList(FrameworkElement owner, IReadOnlyList<PluginManifest> plugins)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(NewFolder(owner));
        menu.Items.Add(Item(Loc.T("Разложить автоматически", "Arrange automatically"), "\uE8CB", () => Change(folders => PluginFolders.Arrange(folders, plugins))));
        return menu;
    }

    /// <summary>Меню папки.</summary>
    /// <param name="owner">Элемент окна, над которым показывать диалог.</param>
    /// <param name="hub">Связь с хабом.</param>
    /// <param name="name">Название папки.</param>
    public static MenuFlyout ForFolder(FrameworkElement owner, HubConnection hub, string name)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Item(Loc.T("Переименовать…", "Rename…"), "\uE8AC", async () =>
        {
            if (await AskNameAsync(owner, name) is { } newName) Change(folders => PluginFolders.Rename(folders, name, newName));
        }));
        menu.Items.Add(IconMenu.ForFolder(owner, hub, name));
        menu.Items.Add(Shift(Loc.T("Выше", "Move up"), "\uE74A", name, -1));
        menu.Items.Add(Shift(Loc.T("Ниже", "Move down"), "\uE74B", name, 1));
        menu.Items.Add(NestTo(name));
        menu.Items.Add(Item(Loc.T("Убрать папку, плагины оставить", "Remove the folder, keep the plugins"), "\uE74D", () => Change(folders => PluginFolders.Delete(folders, name))));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(NewFolder(owner));
        menu.Items.Add(Item(Loc.T("Новая папка внутри…", "New folder inside…"), "\uE8F4", async () =>
        {
            if (await AskNameAsync(owner, null) is { } inner) Change(folders => PluginFolders.Nest(PluginFolders.Create(folders, inner), inner, name));
        }));
        return menu;
    }

    // #<UNRV>
    /// <summary>Сдвиг папки на одно место. У крайней папки пункт в её сторону выключен.</summary>
    private static MenuFlyoutItem Shift(string text, string glyph, string name, int by)
    {
        var item = Item(text, glyph, () => Change(folders => PluginFolders.Shift(folders, name, by)));
        item.IsEnabled = PluginFolders.Neighbour(GuiSettings.Current.PluginFolders, name, by) is not null;
        return item;
    }

    // #<UNRV>
    /// <summary>Подменю «Вложить в» для самой папки.</summary>
    private static MenuFlyoutSubItem NestTo(string name)
    {
        var folders = GuiSettings.Current.PluginFolders;
        var current = folders.FirstOrDefault(folder => folder.Name == name)?.Parent;
        var menu = new MenuFlyoutSubItem { Text = Loc.T("Вложить в", "Put inside"), Icon = new FontIcon { Glyph = "\uE8DE" } };
        menu.Items.Add(Place(Loc.T("Верхний уровень", "Top level"), string.Empty));
        foreach (var folder in folders.Where(folder => !PluginFolders.IsInside(folders, folder.Name, name)))
            menu.Items.Add(Place(PluginFolders.PathOf(folders, folder), folder.Name));
        return menu;

        RadioMenuFlyoutItem Place(string text, string parent)
        {
            var item = new RadioMenuFlyoutItem { Text = text, GroupName = "parent:" + name, IsChecked = parent == current };
            item.Click += (_, _) => Change(all => PluginFolders.Nest(all, name, parent));
            return item;
        }
    }

    /// <summary>Подменю «В папку».</summary>
    /// <param name="owner">Элемент окна, над которым показывать диалог.</param>
    /// <param name="plugin">Id плагина.</param>
    public static MenuFlyoutSubItem MoveTo(FrameworkElement owner, string plugin)
    {
        var folders = GuiSettings.Current.PluginFolders;
        var current = PluginFolders.FolderOf(folders, plugin)?.Name;
        var menu = new MenuFlyoutSubItem { Text = Loc.T("В папку", "Move to folder"), Icon = new FontIcon { Glyph = "\uE8DE" } };
        foreach (var folder in folders) menu.Items.Add(Target(PluginFolders.PathOf(folders, folder), plugin, folder.Name, current));
        if (folders.Length > 0)
        {
            menu.Items.Add(Target(Loc.T("Без папки", "No folder"), plugin, null, current));
            menu.Items.Add(new MenuFlyoutSeparator());
        }

        menu.Items.Add(Item(Loc.T("Новая папка…", "New folder…"), "\uE8F4", async () =>
        {
            if (await AskNameAsync(owner, null) is { } name) Change(all => PluginFolders.Move(PluginFolders.Create(all, name), plugin, name));
        }));
        return menu;
    }

    /// <summary>Место, куда можно переложить плагин. Нынешнее отмечено.</summary>
    private static RadioMenuFlyoutItem Target(string text, string plugin, string? folder, string? current)
    {
        var item = new RadioMenuFlyoutItem { Text = text, GroupName = "folder:" + plugin, IsChecked = folder == current };
        item.Click += (_, _) => Change(folders => PluginFolders.Move(folders, plugin, folder));
        return item;
    }

    private static MenuFlyoutItem NewFolder(FrameworkElement owner) => Item(Loc.T("Новая папка…", "New folder…"), "\uE8F4", async () =>
    {
        if (await AskNameAsync(owner, null) is { } name) Change(folders => PluginFolders.Create(folders, name));
    });

    private static MenuFlyoutItem Item(string text, string glyph, Action run)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => run();
        return item;
    }

    /// <summary>Спрашивает название. Пустое и занятое подтвердить нельзя.</summary>
    /// <param name="owner">Элемент окна, над которым показывать диалог.</param>
    /// <param name="current">Нынешнее название или null для новой папки.</param>
    private static async Task<string?> AskNameAsync(FrameworkElement owner, string? current)
    {
        var box = new TextBox { Text = current ?? string.Empty, PlaceholderText = Loc.T("Название", "Name"), MaxLength = MaxName };
        var dialog = new ContentDialog
        {
            XamlRoot = owner.XamlRoot,
            Title = current is null ? Loc.T("Новая папка", "New folder") : Loc.T("Переименовать папку", "Rename the folder"),
            Content = box,
            PrimaryButtonText = current is null ? Loc.T("Создать", "Create") : Loc.T("Сохранить", "Save"),
            CloseButtonText = Loc.T("Отмена", "Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = current is not null,
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = PluginFolders.CanName(GuiSettings.Current.PluginFolders, box.Text, current);
        dialog.Opened += (_, _) => box.SelectAll();

        return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text.Trim() : null;
    }
}
