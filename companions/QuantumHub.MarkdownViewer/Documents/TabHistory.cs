// #<UNRV>
namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>«Назад» и «Вперёд» одной вкладки.</summary>
/// <param name="first">С чего вкладка началась.</param>
internal sealed class TabHistory(HistoryEntry first)
{
    private readonly List<HistoryEntry> _entries = [first];
    private int _index;

    /// <summary>Где вкладка сейчас.</summary>
    public HistoryEntry Current => _entries[_index];
    /// <summary>Есть ли куда вернуться.</summary>
    public bool CanGoBack => _index > 0;
    /// <summary>Есть ли куда пойти вперёд.</summary>
    public bool CanGoForward => _index < _entries.Count - 1;

    /// <summary>Переходит в новое место. Всё, что было впереди, забывается.</summary>
    /// <param name="entry">Новое место.</param>
    /// <param name="scroll">Прокрутка, на которой уходят отсюда.</param>
    public void Go(HistoryEntry entry, double scroll)
    {
        Leave(scroll);
        _entries.RemoveRange(_index + 1, _entries.Count - _index - 1);
        _entries.Add(entry);
        _index++;
    }

    /// <summary>Возвращается на шаг или идёт на шаг вперёд.</summary>
    /// <param name="step">-1 или 1.</param>
    /// <param name="scroll">Прокрутка, на которой уходят отсюда.</param>
    /// <returns>Новое место или <see langword="null"/>, если идти некуда.</returns>
    public HistoryEntry? Move(int step, double scroll)
    {
        if (_index + step < 0 || _index + step >= _entries.Count) return null;
        Leave(scroll);
        _index += step;
        return Current;
    }

    private void Leave(double scroll) => _entries[_index] = Current with { Scroll = scroll };
}
