// #<UNRV>
using System.Text.RegularExpressions;

namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>
/// Решает, куда ведёт ссылка и можно ли туда. Документ бывает чужим, поэтому программы по ссылкам не запускаются, а чужие
/// сетевые папки не открываются: уже одно обращение к ним отдаёт серверу хеш пароля Windows.
/// </summary>
internal static partial class LinkPolicy
{
    private static readonly string[] Documents = [".md", ".markdown"];
    private static readonly string[] Images = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".bmp", ".ico", ".avif"];
    private static readonly string[] Outside = ["http", "https", "mailto"];

    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9+.-]+):")]
    private static partial Regex SchemeOf();

    /// <summary>Документ ли это Markdown.</summary>
    /// <param name="path">Путь или имя.</param>
    public static bool IsDocument(string path) => HasExtension(path, Documents);

    /// <summary>Картинка ли это.</summary>
    /// <param name="path">Путь или имя.</param>
    public static bool IsImage(string path) => HasExtension(path, Images);

    /// <summary>Разбирает ссылку.</summary>
    /// <param name="document">Полный путь документа, в котором она стоит.</param>
    /// <param name="link">Ссылка как в документе.</param>
    public static LinkTarget Resolve(string document, string link)
    {
        if (link.StartsWith(WikiLinkParser.Scheme, StringComparison.Ordinal)) return ResolveWiki(document, Uri.UnescapeDataString(link[WikiLinkParser.Scheme.Length..]));

        var scheme = SchemeOf().Match(link).Groups[1].Value.ToLowerInvariant();
        if (Outside.Contains(scheme)) return Uri.TryCreate(link, UriKind.Absolute, out var uri) ? new(LinkKind.External, uri.AbsoluteUri) : new(LinkKind.Blocked, link);
        if (scheme.Length > 0 && scheme != "file") return new(LinkKind.Blocked, link);

        var (address, anchor) = SplitAnchor(link);
        anchor = Uri.UnescapeDataString(anchor);
        if (address.Length == 0) return new(LinkKind.Anchor, document, anchor);
        return LocalPath(document, address) is { } path ? OfPath(path, anchor) : new(LinkKind.Blocked, link);
    }

    /// <summary>Находит картинку на диске.</summary>
    /// <param name="document">Полный путь документа.</param>
    /// <param name="link">Адрес картинки как в документе.</param>
    /// <returns>Полный путь или <see langword="null"/>, если показывать её нельзя или нечего.</returns>
    public static string? ImagePath(string document, string link)
    {
        var target = Resolve(document, link);
        return target.Kind == LinkKind.Reveal && IsImage(target.Address) && File.Exists(target.Address) ? target.Address : null;
    }

    private static LinkTarget ResolveWiki(string document, string link)
    {
        var (name, anchor) = SplitAnchor(link);
        if (name.Length == 0) return new(LinkKind.Anchor, document, anchor);
        if (LocalPath(document, name, false) is null) return new(LinkKind.Blocked, link);
        return VaultIndex.Find(document, name) is { } path ? OfPath(path, anchor) : new(LinkKind.Missing, name);
    }

    private static LinkTarget OfPath(string path, string anchor)
    {
        if (Directory.Exists(path)) return new(LinkKind.Reveal, path);
        if (!File.Exists(path)) return new(LinkKind.Missing, path);
        return IsDocument(path) ? new(LinkKind.Document, path, anchor) : new(LinkKind.Reveal, path);
    }

    private static (string Address, string Anchor) SplitAnchor(string link)
    {
        var hash = link.IndexOf('#');
        return hash < 0 ? (link, string.Empty) : (link[..hash], link[(hash + 1)..]);
    }

    /// <summary>Полный путь файла или <see langword="null"/>, если он на чужом сервере или это вовсе не файл.</summary>
    private static string? LocalPath(string document, string address, bool unescape = true)
    {
        try
        {
            if (address.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) address = new Uri(address).LocalPath;
            else if (unescape) address = Uri.UnescapeDataString(address);

            address = address.Replace('/', '\\');
            var folder = Path.GetDirectoryName(document)!;
            // Путь от корня считается от корня хранилища, как на сайтах и в Obsidian.
            if (address.StartsWith('\\') && !address.StartsWith(@"\\", StringComparison.Ordinal))
                (folder, address) = (VaultIndex.RootOf(document) ?? folder, address.TrimStart('\\'));

            var path = Path.GetFullPath(Path.Combine(folder, address));
            if (path.LastIndexOf(':') > 1) return null; // второй поток файла: имя.txt:поток
            return !path.StartsWith(@"\\", StringComparison.Ordinal) || IsSameShare(path, document) ? path : null;
        }
        catch (Exception ex) when (ex is ArgumentException or UriFormatException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Документ сам может лежать на сервере: тогда его соседи не опаснее его самого.</summary>
    private static bool IsSameShare(string path, string document) =>
        document.StartsWith(@"\\", StringComparison.Ordinal) &&
        string.Equals(Path.GetPathRoot(path), Path.GetPathRoot(document), StringComparison.OrdinalIgnoreCase);

    private static bool HasExtension(string path, string[] extensions) =>
        extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
}
