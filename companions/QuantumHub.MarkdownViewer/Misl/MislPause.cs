// #<UNRV>
using System.Diagnostics;
using System.Text.Json;

namespace QuantumHub.MarkdownViewer.Misl;

/// <summary>
/// Просят ли скрипты MiSL остановить сервер: пока его файлы заняты, новую версию не поставить. Просьба лежит в файле с
/// номером процесса, и если тот процесс уже закончился, она не действует.
/// </summary>
internal static class MislPause
{
    /// <summary>Действует ли просьба сейчас.</summary>
    /// <param name="records">Папка с записями об установках.</param>
    public static bool IsAsked(string records)
    {
        var path = Path.Combine(records, "server.pause.json");
        if (!File.Exists(path)) return false;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            using var owner = Process.GetProcessById(json.RootElement.GetProperty("Process").GetInt32());
            return true;
        }
        catch (ArgumentException)
        {
            return false; // такого процесса нет
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return true; // файл как раз пишут
        }
    }
}
