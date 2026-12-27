// #<UNRV>
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Gui.Services;

/// <summary>
/// Действия над папками плагинов. Каждое возвращает новый список, а хранит его <see cref="GuiSettings"/>.
/// От WinUI не зависит, поэтому проверяется тестами.
/// </summary>
public static class PluginFolders
{
    /// <summary>Плагины папки в том порядке, в котором их отдал хаб.</summary>
    /// <param name="folder">Папка.</param>
    /// <param name="plugins">Плагины от хаба.</param>
    public static IReadOnlyList<PluginInfo> Inside(PluginFolder folder, IEnumerable<PluginInfo> plugins) =>
        plugins.Where(plugin => folder.Plugins.Contains(plugin.Manifest.Id)).ToList();

    /// <summary>Плагины, которые ни в какой папке не лежат.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="plugins">Плагины от хаба.</param>
    public static IReadOnlyList<PluginInfo> Loose(IReadOnlyList<PluginFolder> folders, IEnumerable<PluginInfo> plugins) =>
        plugins.Where(plugin => FolderOf(folders, plugin.Manifest.Id) is null).ToList();

    /// <summary>Папка плагина или null.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="plugin">Id плагина.</param>
    public static PluginFolder? FolderOf(IReadOnlyList<PluginFolder> folders, string plugin) =>
        folders.FirstOrDefault(folder => folder.Plugins.Contains(plugin));

    /// <summary>Можно ли так назвать папку: название не пустое и не занято.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Новое название.</param>
    /// <param name="current">Нынешнее название, если папку переименовывают.</param>
    public static bool CanName(IReadOnlyList<PluginFolder> folders, string name, string? current = null) =>
        name.Trim().Length > 0 && !folders.Any(folder => folder.Name != current && Same(folder.Name, name.Trim()));

    /// <summary>Добавляет пустую папку в конец. Занятое название ничего не меняет.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Название.</param>
    public static PluginFolder[] Create(IReadOnlyList<PluginFolder> folders, string name) =>
        CanName(folders, name) ? [.. folders, new PluginFolder { Name = name.Trim() }] : [.. folders];

    /// <summary>Переименовывает папку. Занятое название ничего не меняет.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Нынешнее название.</param>
    /// <param name="newName">Новое название.</param>
    public static PluginFolder[] Rename(IReadOnlyList<PluginFolder> folders, string name, string newName) =>
        CanName(folders, newName, name)
            ? [.. folders.Select(folder => folder with
            {
                Name = folder.Name == name ? newName.Trim() : folder.Name,
                Parent = folder.Parent == name ? newName.Trim() : folder.Parent,
            })]
            : [.. folders];

    /// <summary>Убирает папку. Её плагины не удаляются, а возвращаются в общий список, вложенные папки поднимаются на её уровень.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Название.</param>
    public static PluginFolder[] Delete(IReadOnlyList<PluginFolder> folders, string name) =>
        [.. folders.Where(folder => folder.Name != name).Select(folder => folder.Parent != name ? folder
            : folder with { Parent = folders.First(removed => removed.Name == name).Parent })];

    /// <summary>Иконка папки или пустая строка.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Название.</param>
    public static string IconOf(IReadOnlyList<PluginFolder> folders, string name) =>
        folders.FirstOrDefault(folder => folder.Name == name)?.Icon ?? string.Empty;

    /// <summary>Меняет иконку папки.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Название.</param>
    /// <param name="icon">Имя из хранилища или пустая строка.</param>
    public static PluginFolder[] SetIcon(IReadOnlyList<PluginFolder> folders, string name, string icon) =>
        Change(folders, name, folder => folder with { Icon = icon });

    /// <summary>Раскрывает или сворачивает папку.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Название.</param>
    /// <param name="open">Раскрыть.</param>
    public static PluginFolder[] SetOpen(IReadOnlyList<PluginFolder> folders, string name, bool open) =>
        Change(folders, name, folder => folder with { Open = open });

    // #<UNRV>
    /// <summary>Папки, которые лежат прямо в указанной.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="parent">Название или пустая строка для верхнего уровня.</param>
    public static IReadOnlyList<PluginFolder> Children(IReadOnlyList<PluginFolder> folders, string parent) =>
        folders.Where(folder => folder.Parent == parent).ToList();

    // #<UNRV>
    /// <summary>Лежит ли папка внутри другой на любой глубине. Сама в себе папка тоже лежит.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Какая.</param>
    /// <param name="outer">В какой.</param>
    public static bool IsInside(IReadOnlyList<PluginFolder> folders, string name, string outer)
    {
        // Шагов не больше, чем папок: в испорченном файле папки могут лежать друг в друге по кругу.
        for (var step = 0; step <= folders.Count && name.Length > 0; step++)
        {
            if (name == outer) return true;
            name = folders.FirstOrDefault(folder => folder.Name == name)?.Parent ?? string.Empty;
        }

        return false;
    }

    // #<UNRV>
    /// <summary>Название вместе с внешними папками: «Телефон / Плагины».</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="folder">Папка.</param>
    public static string PathOf(IReadOnlyList<PluginFolder> folders, PluginFolder folder) =>
        folders.FirstOrDefault(outer => outer.Name == folder.Parent) is { } parent ? $"{PathOf(folders, parent)} / {folder.Name}" : folder.Name;

    // #<UNRV>
    /// <summary>Кладёт папку в другую, последней. В саму себя и в свои же вложенные нельзя.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Какую.</param>
    /// <param name="parent">Куда. Пустая строка значит на верхний уровень.</param>
    public static PluginFolder[] Nest(IReadOnlyList<PluginFolder> folders, string name, string parent)
    {
        if (folders.FirstOrDefault(folder => folder.Name == name) is not { } moved || moved.Parent == parent) return [.. folders];
        if (parent.Length > 0 && (!folders.Any(folder => folder.Name == parent) || IsInside(folders, parent, name))) return [.. folders];

        return [.. folders.Where(folder => folder.Name != name), moved with { Parent = parent }];
    }

    // #<UNRV>
    /// <summary>Ставит папку перед другой, на тот же уровень.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Какую.</param>
    /// <param name="before">Перед какой.</param>
    public static PluginFolder[] Place(IReadOnlyList<PluginFolder> folders, string name, string before)
    {
        if (folders.FirstOrDefault(folder => folder.Name == name) is not { } moved ||
            folders.FirstOrDefault(folder => folder.Name == before) is not { } next || IsInside(folders, before, name)) return [.. folders];

        var rest = folders.Where(folder => folder.Name != name).ToList();
        rest.Insert(rest.IndexOf(next), moved with { Parent = next.Parent });
        return [.. rest];
    }

    // #<UNRV>
    /// <summary>Сосед папки на том же уровне или null, если она крайняя.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Название.</param>
    /// <param name="by">-1 сосед сверху, 1 снизу.</param>
    public static PluginFolder? Neighbour(IReadOnlyList<PluginFolder> folders, string name, int by)
    {
        if (folders.FirstOrDefault(folder => folder.Name == name) is not { } own) return null;
        var level = Children(folders, own.Parent).ToList();
        return level.ElementAtOrDefault(level.IndexOf(own) + by);
    }

    // #<UNRV>
    /// <summary>Меняет папку местами с соседом. Крайняя остаётся на месте.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Название.</param>
    /// <param name="by">-1 вверх, 1 вниз.</param>
    public static PluginFolder[] Shift(IReadOnlyList<PluginFolder> folders, string name, int by) =>
        Neighbour(folders, name, by) is not { } other ? [.. folders]
        : by < 0 ? Place(folders, name, other.Name)
        : Place(folders, other.Name, name);

    /// <summary>Кладёт плагин в папку, забирая его из прежней.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="plugin">Id плагина.</param>
    /// <param name="name">Название папки или null, чтобы вернуть плагин в общий список.</param>
    public static PluginFolder[] Move(IReadOnlyList<PluginFolder> folders, string plugin, string? name)
    {
        // Папку могли убрать, пока плагин тащили: тогда он остаётся где был.
        if (name is not null && !folders.Any(folder => folder.Name == name)) return [.. folders];

        var without = folders.Select(folder => folder with { Plugins = [.. folder.Plugins.Where(id => id != plugin)] }).ToList();
        return name is null ? [.. without] : Change(without, name, folder => folder with { Plugins = [.. folder.Plugins, plugin] });
    }

    /// <summary>
    /// Раскладывает по папкам VR, Discord, «Телефон» и «Звук» плагины из общего списка, дополнения телефона в «Плагины» внутри «Телефона». То, что пользователь уже разложил, не трогает.
    /// </summary>
    /// <param name="folders">Папки.</param>
    /// <param name="plugins">Id установленных плагинов.</param>
    public static PluginFolder[] Arrange(IReadOnlyList<PluginFolder> folders, IEnumerable<string> plugins)
    {
        PluginFolder[] result = [.. folders];
        foreach (var plugin in plugins)
        {
            if (FolderOf(result, plugin) is not null || Theme(plugin) is not { } theme) continue;

            result = Create(result, theme);
            var target = result.First(folder => Same(folder.Name, theme)).Name;
            // Плагинов для телефона много, а главный из них один: остальные лежат на уровень глубже.
            if (IsPhoneAddon(plugin))
            {
                var inner = Loc.T("Плагины", "Plugins");
                if (CanName(result, inner)) result = Nest(Create(result, inner), inner, target);
                target = result.First(folder => Same(folder.Name, inner)).Name;
            }

            result = Move(result, plugin, target);
        }

        return result;
    }

    /// <summary>Исправляет то, чего не может быть: пустые и повторные названия, плагин сразу в двух папках.</summary>
    /// <param name="folders">Папки из файла.</param>
    public static PluginFolder[] Normalize(PluginFolder[]? folders)
    {
        if (folders is null || folders.Length == 0) return [];

        var result = new List<PluginFolder>();
        var taken = new HashSet<string>();
        foreach (var folder in folders)
        {
            if (folder?.Name is null || !CanName(result, folder.Name)) continue;
            result.Add(folder with { Name = folder.Name.Trim(), Parent = folder.Parent?.Trim() ?? string.Empty, Icon = folder.Icon ?? string.Empty, Plugins = [.. (folder.Plugins ?? []).Where(id => id is not null && taken.Add(id))] });
        }

        // Внешняя папка должна существовать и не лежать внутри своей же вложенной.
        for (var i = 0; i < result.Count; i++)
        {
            var folder = result[i];
            var parent = folder.Parent;
            result[i] = folder with { Parent = string.Empty };
            if (result.Any(outer => outer.Name == parent) && !IsInside(result, parent, folder.Name)) result[i] = folder with { Parent = parent };
        }

        return [.. result];
    }

    /// <summary>Подходящая папка по первой знакомой части id: у qh.mobile.discord это телефон, а не Discord.</summary>
    private static string? Theme(string plugin) => plugin.Split('.').Select(part => part.ToLowerInvariant() switch
    {
        "vr" or "vrchat" or "steamvr" => "VR",
        "discord" => "Discord",
        "mobile" or "phone" => Loc.T("Телефон", "Phone"),
        "audio" or "sound" or "music" => Loc.T("Звук", "Sound"),
        _ => null,
    }).FirstOrDefault(theme => theme is not null);

    // #<UNRV>
    /// <summary>Дополнение к плагину телефона: после "mobile" в id есть что-то ещё.</summary>
    private static bool IsPhoneAddon(string plugin)
    {
        var parts = plugin.Split('.');
        return Theme(plugin) == Loc.T("Телефон", "Phone") && !parts[^1].Equals("mobile", StringComparison.OrdinalIgnoreCase) && !parts[^1].Equals("phone", StringComparison.OrdinalIgnoreCase);
    }

    private static PluginFolder[] Change(IReadOnlyList<PluginFolder> folders, string name, Func<PluginFolder, PluginFolder> change) =>
        [.. folders.Select(folder => folder.Name == name ? change(folder) : folder)];

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.CurrentCultureIgnoreCase);
}
