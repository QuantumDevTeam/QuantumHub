// #<UNRV>
namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>
/// Ищет файл по имени, как Obsidian: сначала рядом и от корня хранилища, потом во всех его папках. Хранилище узнаётся по
/// папке <c>.obsidian</c>. Без неё поиска по папкам нет: иначе пришлось бы читать весь диск.
/// </summary>
internal static class VaultIndex
{
    private const string Mark = ".obsidian";

    private static readonly EnumerationOptions Everywhere = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
    };

    /// <summary>Корень хранилища, в котором лежит документ.</summary>
    /// <param name="document">Полный путь документа.</param>
    public static string? RootOf(string document)
    {
        for (var folder = Path.GetDirectoryName(document); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (Directory.Exists(Path.Combine(folder, Mark))) return folder;
        }

        return null;
    }

    /// <summary>Находит файл.</summary>
    /// <param name="document">Полный путь документа, в котором стоит ссылка.</param>
    /// <param name="name">Имя или путь, у заметки можно без расширения.</param>
    /// <returns>Полный путь или <see langword="null"/>.</returns>
    public static string? Find(string document, string name)
    {
        name = name.Replace('/', '\\').TrimStart('\\');
        var root = RootOf(document);
        string[] names = LinkPolicy.IsDocument(name) ? [name] : [name + ".md", name];
        foreach (var folder in new[] { Path.GetDirectoryName(document), root })
        {
            if (folder is null) continue;
            if (names.Select(one => Path.GetFullPath(Path.Combine(folder, one))).FirstOrDefault(File.Exists) is { } near) return near;
        }

        if (root is null || name.Contains("..", StringComparison.Ordinal)) return null;
        return names.Select(one => Directory.EnumerateFiles(root, "*", Everywhere)
                .Where(path => path.EndsWith('\\' + one, StringComparison.OrdinalIgnoreCase) && !IsService(root, path))
                .OrderBy(path => path.Count(c => c == '\\')).ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault())
            .FirstOrDefault(path => path is not null);
    }

    /// <summary>Лежит ли файл в служебной папке вроде <c>.obsidian</c> или <c>.trash</c>.</summary>
    private static bool IsService(string root, string path) => path.AsSpan(root.Length).Contains(@"\.", StringComparison.Ordinal);
}
