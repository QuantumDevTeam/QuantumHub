// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using QuantumHub.Contracts.Proto;
using QuantumHub.Gui.Services;

namespace QuantumHub.Gui;

/// <summary>Плагины в меню слева: сначала папки, потом плагины без папки.</summary>
internal sealed class PluginMenu
{
    /// <summary>Сторона иконки в пикселях: вдвое больше, чем в меню, чтобы не мылилось при крупном масштабе.</summary>
    private const int IconSize = 32;
    private const string FolderGlyph = "\uE8B7";
    private const string PluginGlyph = "\uEA86";

    /// <summary>Префикс тега пункта, ведущего на плагин.</summary>
    public const string TagPrefix = "plugin:";

    /// <summary>Начало тега папки, дальше название внешней.</summary>
    private const string FolderTag = "folder:";

    private readonly NavigationView _nav;
    private readonly NavigationViewItemHeader _header;
    private readonly HubConnection _hub;
    /// <summary>Папки по названию.</summary>
    private readonly Dictionary<string, NavigationViewItem> _folders = [];
    /// <summary>
    /// Плагины по папке и id. Плагин в другой папке это новый пункт: переставлять готовый между уровнями NavigationView не умеет.
    /// </summary>
    private readonly Dictionary<(string? Folder, string Id), NavigationViewItem> _plugins = [];
    /// <summary>Какая иконка сейчас стоит у пункта: менять её стоит, только когда выбрали другую.</summary>
    private readonly Dictionary<NavigationViewItem, string> _icons = [];
    /// <summary>Папки, внутри которых сломан плагин.</summary>
    private readonly HashSet<string> _broken = [];
    /// <summary>Папки раскрываем мы сами, а не пользователь.</summary>
    private bool _applying;

    /// <summary>Создаёт меню.</summary>
    /// <param name="nav">Панель навигации.</param>
    /// <param name="header">Заголовок, после которого идут плагины.</param>
    /// <param name="hub">Связь с хабом.</param>
    public PluginMenu(NavigationView nav, NavigationViewItemHeader header, HubConnection hub)
    {
        _nav = nav;
        _header = header;
        _hub = hub;
        nav.Expanding += (_, args) => OnToggled(args.ExpandingItemContainer, true);
        nav.Collapsed += (_, args) => OnToggled(args.CollapsedItemContainer, false);
        // Узкое меню сворачивает папки само, поэтому после открытия их надо вернуть.
        nav.PaneOpened += (_, _) => ApplyOpen();
        nav.PaneClosed += (_, _) => ShowFolderBadges();
    }

    /// <summary>Пункт плагина, даже если он внутри папки.</summary>
    /// <param name="tag">Тег пункта.</param>
    public NavigationViewItem? Find(string? tag) => _plugins.Values.FirstOrDefault(item => (string)item.Tag == tag);

    /// <summary>Приводит меню к тому, что установлено и разложено.</summary>
    /// <param name="plugins">Плагины от хаба.</param>
    public void Show(IReadOnlyList<PluginInfo> plugins)
    {
        var settings = GuiSettings.Current;
        // Выключенный плагин убираем из меню, его страница остаётся доступна из списка плагинов.
        var visible = plugins.Where(plugin => settings.MenuPlugins == "all" || (settings.MenuPlugins == "enabled" && plugin.Enabled)).ToList();
        PluginFolder[] folders = settings.MenuPlugins == "none" ? [] : settings.PluginFolders;
        _header.ContextFlyout = FolderMenu.ForList(_nav, plugins.Select(plugin => plugin.Manifest.Id).ToList());

        var top = new List<object>();
        var used = new HashSet<(string?, string)>();
        _broken.Clear();
        foreach (var folder in PluginFolders.Children(folders, string.Empty)) top.Add(ShowFolder(folders, folder, visible, used));

        top.AddRange(PluginFolders.Loose(folders, visible).Select(plugin => PluginItem(null, plugin, used)));
        Sync(_nav.MenuItems, _nav.MenuItems.IndexOf(_header) + 1, top);

        foreach (var name in _folders.Keys.Where(name => !folders.Any(folder => folder.Name == name)).ToList()) _folders.Remove(name);
        foreach (var key in _plugins.Keys.Where(key => !used.Contains(key)).ToList()) _plugins.Remove(key);
        foreach (var item in _icons.Keys.Where(item => !_folders.ContainsValue(item) && !_plugins.ContainsValue(item)).ToList()) _icons.Remove(item);
        ApplyOpen();
    }

    // #<UNRV>
    /// <summary>Наполняет пункт папки: сначала вложенные папки, потом плагины.</summary>
    private NavigationViewItem ShowFolder(PluginFolder[] folders, PluginFolder folder, IReadOnlyList<PluginInfo> visible, HashSet<(string?, string)> used)
    {
        var inner = PluginFolders.Children(folders, folder.Name);
        var plugins = PluginFolders.Inside(folder, visible);
        var item = FolderItem(folder);
        var wanted = new List<object>();
        foreach (var child in inner) wanted.Add(ShowFolder(folders, child, visible, used));
        wanted.AddRange(plugins.Select(plugin => PluginItem(folder.Name, plugin, used)));

        if (plugins.Any(IsBroken) || inner.Any(child => _broken.Contains(child.Name))) _broken.Add(folder.Name);
        ShowIcon(item, folder.Icon, string.Empty, FolderGlyph);
        Sync(item.MenuItems, 0, wanted);
        return item;
    }

    /// <summary>Хранилище иконок поменялось: при следующем показе они загрузятся заново.</summary>
    public void ForgetIcons() => _icons.Clear();

    private NavigationViewItem FolderItem(PluginFolder folder)
    {
        var name = folder.Name;
        // Переложенная папка это новый пункт, как и плагин: готовый между уровнями не переставить.
        if (_folders.TryGetValue(name, out var item) && (string)item.Tag == FolderTag + folder.Parent)
        {
            item.ContextFlyout = FolderMenu.ForFolder(_nav, _hub, name);
            return item;
        }

        // Папка ничего не открывает, поэтому и выделяться не должна.
        item = new NavigationViewItem
        {
            Content = name,
            Tag = FolderTag + folder.Parent,
            Icon = new FontIcon { Glyph = FolderGlyph },
            SelectsOnInvoked = false,
            ContextFlyout = FolderMenu.ForFolder(_nav, _hub, name),
        };
        _folders[name] = item;
        return item;
    }

    private NavigationViewItem PluginItem(string? folder, PluginInfo plugin, HashSet<(string?, string)> used)
    {
        var id = plugin.Manifest.Id;
        used.Add((folder, id));
        if (!_plugins.TryGetValue((folder, id), out var item))
        {
            item = new NavigationViewItem { Tag = TagPrefix + id, Icon = new FontIcon { Glyph = PluginGlyph } };
            _plugins[(folder, id)] = item;
        }

        ShowIcon(item, PluginIcons.Of(plugin.Manifest), id, PluginGlyph);

        item.Content = plugin.Manifest.Name.Length > 0 ? plugin.Manifest.Name : id;
        item.InfoBadge = Badge(IsBroken(plugin));
        var menu = new MenuFlyout();
        menu.Items.Add(FolderMenu.MoveTo(_nav, id));
        menu.Items.Add(IconMenu.ForPlugin(_nav, _hub, plugin.Manifest));
        item.ContextFlyout = menu;
        return item;
    }

    /// <summary>Приводит часть списка к нужной, не трогая пункты, которые уже на месте: иначе меню мигает.</summary>
    /// <param name="items">Список пунктов.</param>
    /// <param name="start">С какого места менять.</param>
    /// <param name="wanted">Что должно быть.</param>
    private static void Sync(IList<object> items, int start, IReadOnlyList<object> wanted)
    {
        for (var i = items.Count - 1; i >= start; i--)
        {
            if (!wanted.Contains(items[i])) items.RemoveAt(i);
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            if (start + i < items.Count && ReferenceEquals(items[start + i], wanted[i])) continue;
            items.Remove(wanted[i]);
            items.Insert(start + i, wanted[i]);
        }
    }

    /// <summary>Пользователь раскрыл или свернул папку.</summary>
    private void OnToggled(NavigationViewItemBase? container, bool open)
    {
        if (_folders.FirstOrDefault(pair => ReferenceEquals(pair.Value, container)).Key is not { } name) return;
        ShowBadge(name, open);
        // В узком меню папка раскрывается всплывающим списком, запоминать это незачем.
        if (_applying || !_nav.IsPaneOpen) return;
        if (GuiSettings.Current.PluginFolders.FirstOrDefault(folder => folder.Name == name) is { } folder && folder.Open != open)
            FolderMenu.Change(folders => PluginFolders.SetOpen(folders, name, open));
    }

    /// <summary>Раскрывает папки так, как запомнено.</summary>
    private void ApplyOpen()
    {
        if (_nav.IsPaneOpen)
        {
            _applying = true;
            foreach (var folder in GuiSettings.Current.PluginFolders)
            {
                if (_folders.TryGetValue(folder.Name, out var item) && item.IsExpanded != folder.Open) item.IsExpanded = folder.Open;
            }

            _applying = false;
        }

        ShowFolderBadges();
    }

    private void ShowFolderBadges()
    {
        foreach (var (name, item) in _folders) ShowBadge(name, item.IsExpanded && _nav.IsPaneOpen);
    }

    /// <summary>Отметка на свёрнутой папке: в раскрытой её видно на самом плагине.</summary>
    private void ShowBadge(string name, bool open) => _folders[name].InfoBadge = Badge(!open && _broken.Contains(name));

    private static bool IsBroken(PluginInfo plugin) =>
        GuiSettings.Current.ProblemBadges && plugin.State is PluginState.Faulted or PluginState.Blocked;

    /// <summary>Красная отметка на пункте сломанного плагина.</summary>
    private static InfoBadge? Badge(bool show) =>
        show ? new InfoBadge { Style = (Style)Application.Current.Resources["CriticalIconInfoBadgeStyle"] } : null;

    /// <summary>Ставит пункту иконку. Пока она загружается или если её нет, виден обычный символ.</summary>
    /// <param name="item">Пункт.</param>
    /// <param name="icon">Имя из хранилища, ресурс плагина или пустая строка.</param>
    /// <param name="plugin">Чей ресурс.</param>
    /// <param name="glyph">Обычный символ.</param>
    private void ShowIcon(NavigationViewItem item, string icon, string plugin, string glyph)
    {
        if (_icons.TryGetValue(item, out var shown) && shown == icon) return;
        _icons[item] = icon;
        if (icon.Length == 0) item.Icon = new FontIcon { Glyph = glyph };
        else _ = LoadIconAsync(item, icon, plugin, glyph);
    }

    private async Task LoadIconAsync(NavigationViewItem item, string icon, string plugin, string glyph)
    {
        var symbol = await PluginIcons.GlyphAsync(_hub, icon);
        var image = symbol is null ? await PluginIcons.LoadAsync(_hub, icon, plugin, IconSize) : null;
        // Пока эта загружалась, могли выбрать другую.
        if (!_icons.TryGetValue(item, out var wanted) || wanted != icon) return;
        item.Icon = image is null ? new FontIcon { Glyph = symbol ?? glyph } : new ImageIcon { Source = image };
    }
}
