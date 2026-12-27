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
        CanName(folders, newName, name) ? Change(folders, name, folder => folder with { Name = newName.Trim() }) : [.. folders];

    /// <summary>Убирает папку. Её плагины не удаляются, а возвращаются в общий список.</summary>
    /// <param name="folders">Папки.</param>
    /// <param name="name">Название.</param>
    public static PluginFolder[] Delete(IReadOnlyList<PluginFolder> folders, string name) =>
        [.. folders.Where(folder => folder.Name != name)];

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
    /// Раскладывает по папкам VR, Discord, «Телефон» и «Звук» плагины из общего списка. То, что пользователь уже разложил, не трогает.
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
            result = Move(result, plugin, result.First(folder => Same(folder.Name, theme)).Name);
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
            result.Add(folder with { Name = folder.Name.Trim(), Icon = folder.Icon ?? string.Empty, Plugins = [.. (folder.Plugins ?? []).Where(id => id is not null && taken.Add(id))] });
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

    private static PluginFolder[] Change(IReadOnlyList<PluginFolder> folders, string name, Func<PluginFolder, PluginFolder> change) =>
        [.. folders.Select(folder => folder.Name == name ? change(folder) : folder)];

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.CurrentCultureIgnoreCase);
}
