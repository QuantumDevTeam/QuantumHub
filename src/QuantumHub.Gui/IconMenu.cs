// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;
using QuantumHub.Gui.Services;

namespace QuantumHub.Gui;

/// <summary>Пункты «Сменить иконку…»: одни и те же в меню слева и на странице «Плагины».</summary>
internal static class IconMenu
{
    /// <summary>Пункт для плагина.</summary>
    /// <param name="owner">Элемент окна, над которым показывать диалог.</param>
    /// <param name="hub">Связь с хабом.</param>
    /// <param name="manifest">Манифест плагина.</param>
    public static MenuFlyoutItem ForPlugin(FrameworkElement owner, HubConnection hub, PluginManifest manifest)
    {
        var id = manifest.Id;
        return Item(owner, hub, () => GuiSettings.Current.PluginIcons.ContainsKey(id) ? Loc.T("Как у плагина", "Plugin's own") : null,
            icon => GuiSettings.Update(settings =>
            {
                var icons = new Dictionary<string, string>(settings.PluginIcons);
                if (icon.Length > 0) icons[id] = icon;
                else icons.Remove(id);
                return settings with { PluginIcons = icons };
            }));
    }

    /// <summary>Пункт для папки.</summary>
    /// <param name="owner">Элемент окна, над которым показывать диалог.</param>
    /// <param name="hub">Связь с хабом.</param>
    /// <param name="folder">Название папки.</param>
    public static MenuFlyoutItem ForFolder(FrameworkElement owner, HubConnection hub, string folder) =>
        Item(owner, hub, () => PluginFolders.IconOf(GuiSettings.Current.PluginFolders, folder).Length > 0 ? Loc.T("Обычная папка", "Plain folder") : null,
            icon => FolderMenu.Change(folders => PluginFolders.SetIcon(folders, folder, icon)));

    private static MenuFlyoutItem Item(FrameworkElement owner, HubConnection hub, Func<string?> reset, Action<string> set)
    {
        var item = new MenuFlyoutItem { Text = Loc.T("Сменить иконку…", "Change icon…"), Icon = new FontIcon { Glyph = "\uE790" } };
        item.Click += async (_, _) =>
        {
            if (await IconPicker.AskAsync(owner, hub, reset()) is { } icon) set(icon);
        };
        return item;
    }
}
