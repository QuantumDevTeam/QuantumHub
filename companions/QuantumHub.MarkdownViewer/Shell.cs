// #<UNRV>
using System.ComponentModel;
using System.Diagnostics;

namespace QuantumHub.MarkdownViewer;

/// <summary>Всё, что программа открывает снаружи.</summary>
internal static class Shell
{
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// <summary>Открывает адрес в браузере или почтовой программе. Что адрес именно такой, проверяет <see cref="Documents.LinkPolicy"/>.</summary>
    /// <param name="address">Адрес.</param>
    public static bool Browse(string address) => Start(new ProcessStartInfo(address) { UseShellExecute = true });

    /// <summary>Показывает файл в проводнике, а папку открывает. Сам файл не запускается.</summary>
    /// <param name="path">Полный путь.</param>
    public static bool Reveal(string path) => Start(new ProcessStartInfo(Path.Combine(Windows, "explorer.exe"))
    {
        Arguments = Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"",
    });

    /// <summary>Открывает документ в Блокноте.</summary>
    /// <param name="path">Полный путь.</param>
    public static bool Notepad(string path) => Start(new ProcessStartInfo(Path.Combine(Windows, "System32", "notepad.exe")) { ArgumentList = { path } });

    private static bool Start(ProcessStartInfo start)
    {
        try
        {
            Process.Start(start)?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }
}
