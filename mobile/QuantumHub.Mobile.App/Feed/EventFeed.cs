// #<UNRV>
using System.Text.Json;
using QuantumHub.Mobile.Protocol;

namespace QuantumHub.Mobile.App;

/// <summary>Лента событий: что приходило с ПК и что было со связью. Хранит последние и переживает перезапуск приложения.</summary>
/// <param name="path">Файл ленты.</param>
internal sealed class EventFeed(string path)
{
    /// <summary>Сколько событий помнить.</summary>
    public const int Limit = 100;

    private readonly Lock _gate = new();
    private List<FeedEntry>? _entries;

    /// <summary>Лента поменялась. Вызывается не на главном потоке.</summary>
    public event Action? Changed;

    /// <summary>События, новые сверху.</summary>
    public IReadOnlyList<FeedEntry> Entries
    {
        get
        {
            lock (_gate) return [.. Load()];
        }
    }

    /// <summary>
    /// Добавляет событие наверх. Повтор прежнего верхнего только обновляет его время: ПК, который час не отвечает, не должен вытеснить
    /// всё остальное.
    /// </summary>
    /// <param name="entry">Событие.</param>
    public void Add(FeedEntry entry)
    {
        lock (_gate)
        {
            var entries = Load();
            if (entries.Count > 0 && entries[0] with { At = entry.At } == entry) entries.RemoveAt(0);
            else if (entry.Key is not null) entries.RemoveAll(old => old.Key == entry.Key);
            entries.Insert(0, entry);
            if (entries.Count > Limit) entries.RemoveRange(Limit, entries.Count - Limit);
            Save(entries);
        }

        Changed?.Invoke();
    }

    /// <summary>Забывает всё.</summary>
    public void Clear()
    {
        lock (_gate) Save(_entries = []);
        Changed?.Invoke();
    }

    private List<FeedEntry> Load()
    {
        if (_entries is not null) return _entries;
        try
        {
            _entries = File.Exists(path) ? JsonSerializer.Deserialize<List<FeedEntry>>(File.ReadAllBytes(path), LinkJson.Options) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // Испорченная лента — не повод падать, начнём новую.
        }

        return _entries ??= [];
    }

    private void Save(List<FeedEntry> entries)
    {
        try
        {
            File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(entries, LinkJson.Options));
        }
        catch (IOException)
        {
            // Нет места: лента останется до перезапуска.
        }
    }
}
