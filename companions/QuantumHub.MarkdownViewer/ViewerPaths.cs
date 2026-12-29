// #<UNRV>
namespace QuantumHub.MarkdownViewer;

/// <summary>Где программа хранит своё.</summary>
/// <param name="Data">Папка данных.</param>
internal sealed record ViewerPaths(string Data)
{
    private const long MaxLogBytes = 512 * 1024;

    /// <summary>Обычная папка данных. Там только кеш и размер окна, поэтому она не переезжает с профилем.</summary>
    public static string Default => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuantumHub", "MarkdownViewer");

    /// <summary>Папка WebView2.</summary>
    public string Web => Path.Combine(Data, "web");
    /// <summary>Размер и место окна.</summary>
    public string Window => Path.Combine(Data, "window.json");

    /// <summary>Пишет в журнал.</summary>
    /// <param name="message">Текст.</param>
    public void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Data);
            var file = new FileInfo(Path.Combine(Data, "viewer.log"));
            if (file is { Exists: true, Length: > MaxLogBytes }) file.Delete();
            File.AppendAllText(file.FullName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Без журнала можно обойтись.
        }
    }
}
