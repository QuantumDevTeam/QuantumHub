// #<UNRV>
using System.Text.Json;

namespace QuantumHub.MarkdownViewer.Misl;

/// <summary>
/// Установленный на компьютере MiSL. В самой программе от языка нет ничего: и грамматику, и языковой сервер она берёт у него.
/// </summary>
/// <param name="Server">Сборка <c>misl.dll</c>, языковой сервер запускается командой <c>server</c>.</param>
/// <param name="MainScope">Имя главной грамматики.</param>
/// <param name="Grammars">Файлы грамматик по именам.</param>
internal sealed record MislInstallation(string Server, string MainScope, IReadOnlyDictionary<string, string> Grammars)
{
    /// <summary>Папка, где установщик MiSL записывает, что и куда поставил.</summary>
    public static string Records
    {
        get
        {
            var home = Environment.GetEnvironmentVariable("STELLAR_HOME")?.Trim();
            if (string.IsNullOrEmpty(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".stellar");
            return Path.Combine(home, "MirageAPI");
        }
    }

    /// <summary>Ищет MiSL: сначала последнюю записанную установку, потом папку из переменной <c>MIRAGE_ROOT</c>.</summary>
    /// <returns>Установка или <see langword="null"/>, если MiSL нет или он поставлен не до конца.</returns>
    public static MislInstallation? Find() => Find(Records, Environment.GetEnvironmentVariable("MIRAGE_ROOT"));

    /// <summary>Ищет MiSL в заданных местах.</summary>
    /// <param name="records">Папка с записями об установках.</param>
    /// <param name="root">Папка MiSL, если её задали явно.</param>
    public static MislInstallation? Find(string records, string? root) =>
        Registered(records).Append(root?.Trim() ?? string.Empty).Where(folder => folder.Length > 0).Select(Read).FirstOrDefault(found => found is not null);

    private static List<string> Registered(string records) => Try(() =>
    {
        using var json = Open(Path.Combine(records, "installations.json"));
        return json.RootElement.GetProperty("Installations").EnumerateArray().Select(one => one.GetProperty("Root").GetString() ?? string.Empty).ToList();
    }) ?? [];

    private static MislInstallation? Read(string root) => Try(() =>
    {
        using var record = Open(Path.Combine(root, "manifests", "mirage.installation.json"));
        var server = record.RootElement.GetProperty("Command").GetString()!;
        var folder = record.RootElement.GetProperty("TextMate").GetString()!;
        using var bundle = Open(Path.Combine(folder, "package.json"));
        var grammars = bundle.RootElement.GetProperty("contributes").GetProperty("grammars").EnumerateArray()
            .Select(one => (Scope: one.GetProperty("scopeName").GetString()!, File: Path.GetFullPath(Path.Combine(folder, one.GetProperty("path").GetString()!))))
            .Where(one => File.Exists(one.File)).ToList();
        return grammars.Count == 0 ? null : new MislInstallation(server, grammars[0].Scope, grammars.ToDictionary(one => one.Scope, one => one.File));
    });

    private static JsonDocument Open(string path) => JsonDocument.Parse(File.ReadAllText(path));

    /// <summary>Записи пишет чужая программа: любая беда с ними значит, что подсветки просто не будет.</summary>
    private static T? Try<T>(Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or KeyNotFoundException
                                       or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
