// #<UNRV>
namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Замечает, что файл сохранили. Редакторы пишут его по-разному, поэтому несколько событий подряд считаются одним.</summary>
internal sealed class DocumentWatcher : IDisposable
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(150);

    private readonly FileSystemWatcher? _watcher;
    private readonly Timer _timer;

    /// <summary>Начинает следить.</summary>
    /// <param name="path">Полный путь файла.</param>
    /// <param name="changed">Вызывается из чужого потока.</param>
    public DocumentWatcher(string path, Action changed)
    {
        _timer = new Timer(_ =>
        {
            if (File.Exists(path)) changed();
        });
        try
        {
            _watcher = new FileSystemWatcher(Path.GetDirectoryName(path)!, Path.GetFileName(path))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };
            _watcher.Changed += Wait;
            _watcher.Created += Wait;
            _watcher.Renamed += Wait; // многие пишут новый файл рядом и ставят его на место старого
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or PlatformNotSupportedException)
        {
            // Некоторые сетевые папки об изменениях не сообщают: документ просто не обновится сам.
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _watcher?.Dispose();
        _timer.Dispose();
    }

    private void Wait(object sender, FileSystemEventArgs e)
    {
        try
        {
            _timer.Change(Quiet, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Событие пришло, когда вкладку уже закрыли.
        }
    }
}
