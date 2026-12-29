// #<UNRV>
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuantumHub.MarkdownViewer.Misl;

/// <summary>
/// Подсветка MiSL. Грамматика красит код сразу, её читает сама страница, а языковой сервер потом уточняет имена. Сервер один
/// на все вкладки и запускается на первом же коде.
/// </summary>
/// <param name="records">Папка с записями об установках.</param>
/// <param name="find">Ищет установленный MiSL.</param>
internal sealed class MislLanguage(string records, Func<MislInstallation?> find) : IDisposable
{
    private const int MaxFailures = 3;
    private const int MaxKept = 300;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PausePeriod = TimeSpan.FromMilliseconds(500);

    private readonly SemaphoreSlim _queue = new(1, 1);
    private readonly Dictionary<string, IReadOnlyList<MislName>> _kept = [];
    private MislInstallation? _installation;
    private bool _looked;
    private LspConnection? _server;
    private string[] _kinds = [];
    private Timer? _pause;
    private int _failures;

    /// <summary>Подсветка для MiSL, который установлен на этом компьютере.</summary>
    public MislLanguage() : this(MislInstallation.Records, MislInstallation.Find)
    {
    }

    /// <summary>Установленный MiSL. Его могли поставить, пока окно открыто, поэтому неудача не запоминается.</summary>
    public MislInstallation? Installation
    {
        get
        {
            if (_looked && _installation is not null) return _installation;
            _looked = true;
            return _installation = find();
        }
    }

    /// <summary>Узнаёт, что значат имена в коде.</summary>
    /// <param name="language"><c>misl</c> или <c>misn</c>.</param>
    /// <param name="code">Код.</param>
    /// <returns>Имена по порядку. Пусто, если сервера нет: тогда остаются цвета грамматики.</returns>
    public async Task<IReadOnlyList<MislName>> NamesAsync(string language, string code)
    {
        var key = language + "\n" + code;
        await _queue.WaitAsync();
        try
        {
            if (_kept.TryGetValue(key, out var known)) return known;
            if (_failures >= MaxFailures || Installation is not { } installed || MislPause.IsAsked(records)) return [];
            var names = await AskAsync(installed, language, code);
            if (_kept.Count >= MaxKept) _kept.Clear();
            return _kept[key] = names;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or JsonException or FormatException
                                       or System.ComponentModel.Win32Exception)
        {
            // Остановили ради установки MiSL: это не поломка.
            if (!MislPause.IsAsked(records)) _failures++;
            Stop();
            return [];
        }
        finally
        {
            _queue.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Stop();

    /// <summary>Разбирает ответ: на имя по пять чисел, строка и столбец считаются от предыдущего имени.</summary>
    /// <param name="data">Числа от сервера.</param>
    /// <param name="kinds">Названия видов.</param>
    /// <param name="code">Код.</param>
    public static IReadOnlyList<MislName> Read(IReadOnlyList<int> data, IReadOnlyList<string> kinds, string code)
    {
        var lines = new List<int> { 0 };
        for (var i = 0; i < code.Length; i++)
        {
            if (code[i] == '\n') lines.Add(i + 1);
        }

        var names = new List<MislName>();
        var (line, column) = (0, 0);
        for (var i = 0; i + 4 < data.Count; i += 5)
        {
            column = data[i] == 0 ? column + data[i + 1] : data[i + 1];
            line += data[i];
            if (line < 0 || line >= lines.Count || data[i + 3] < 0 || data[i + 3] >= kinds.Count) continue;
            var from = lines[line] + column;
            var to = from + data[i + 2];
            if (from >= 0 && from < to && to <= code.Length) names.Add(new MislName(from, to, kinds[data[i + 3]]));
        }

        return names;
    }

    private async Task<IReadOnlyList<MislName>> AskAsync(MislInstallation installed, string language, string code)
    {
        if (_server is not { IsOpen: true }) await StartAsync(installed);
        var server = _server!;

        // Такого файла нет: текст сервер получает отсюда. Имя одно на все блоки, иначе он помнил бы каждый.
        var uri = new Uri(Path.Combine(Path.GetTempPath(), "quantumhub-markdown", "Block." + language)).AbsoluteUri;
        await server.TellAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = "misl", ["version"] = 1, ["text"] = code },
        });
        var answer = await server.AskAsync("textDocument/semanticTokens/full", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } }, Timeout);
        await server.TellAsync("textDocument/didClose", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } });
        var numbers = answer?["data"]?.AsArray().Select(number => number!.GetValue<int>()).ToArray();
        return Read(numbers ?? [], _kinds, code);
    }

    private async Task StartAsync(MislInstallation installed)
    {
        Stop();
        var dotnet = FindDotNet() ?? throw new IOException("dotnet.exe is not found.");
        var server = _server = new LspConnection(dotnet, installed.Server, "server");
        // Останавливать сервер надо сразу, как попросят, а не при следующем вопросе.
        _pause = new Timer(_ =>
        {
            if (MislPause.IsAsked(records)) server.Dispose();
        }, null, PausePeriod, PausePeriod);

        var answer = await server.AskAsync("initialize", new JsonObject
        {
            ["processId"] = Environment.ProcessId,
            ["rootUri"] = null,
            ["capabilities"] = new JsonObject(),
            // Правила атрибутов – это код на C#: из чужого документа ничего запускаться не должно.
            ["initializationOptions"] = new JsonObject { ["runRules"] = false },
        }, Timeout);
        await server.TellAsync("initialized", new JsonObject());
        _kinds = [.. answer!["capabilities"]!["semanticTokensProvider"]!["legend"]!["tokenTypes"]!.AsArray().Select(kind => kind!.ToString())];
    }

    private void Stop()
    {
        _pause?.Dispose();
        _pause = null;
        _server?.Dispose();
        _server = null;
        _looked = false; // после установки грамматика и сервер могут быть другими
    }

    /// <summary>
    /// Полный путь к dotnet. Просто по имени запускать нельзя: Windows сначала смотрит в текущую папку, а в ней чужой документ.
    /// </summary>
    private static string? FindDotNet() =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Prepend(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet"))
        .Where(Path.IsPathFullyQualified)
        .Select(folder => Path.Combine(folder, "dotnet.exe"))
        .FirstOrDefault(File.Exists);
}
