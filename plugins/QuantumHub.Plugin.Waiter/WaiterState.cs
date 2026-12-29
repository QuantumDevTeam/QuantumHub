// #<UNRV>
namespace QuantumHub.Plugin.Waiter;

/// <summary>Что показывает окно. Живёт в памяти: закрытое окно начинает отсчёт и историю заново.</summary>
public sealed class WaiterState
{
    /// <summary>Самый длинный текст, остальное обрезается.</summary>
    public const int MaxText = 200;
    /// <summary>Сколько прошлых текстов помнить.</summary>
    public const int MaxHistory = 4;

    private readonly List<WaiterEntry> _history = [];
    private WaiterEntry? _current;
    private long _since;
    private int _asked;
    private bool _asking;

    /// <summary>Есть ли что рисовать: окно или поле ввода.</summary>
    public bool NeedsWindow => _current is not null || _asking;

    /// <summary>Открывает окно или меняет текст открытого. Отсчёт при смене текста продолжается.</summary>
    /// <param name="text">Текст.</param>
    /// <param name="now">Текущее время.</param>
    /// <returns><see langword="false"/>, если текст пустой.</returns>
    public bool Show(string text, long now)
    {
        text = text.Trim();
        if (text.Length == 0) return false;
        if (text.Length > MaxText) text = text[..MaxText];

        _asking = false;
        if (_current is null) _since = now;
        else if (_current.Text == text) return true;
        else
        {
            _history.Insert(0, _current);
            if (_history.Count > MaxHistory) _history.RemoveAt(MaxHistory);
        }

        _current = new WaiterEntry(now, text);
        return true;
    }

    /// <summary>Просит открыть поле ввода.</summary>
    public void Ask()
    {
        _asking = true;
        _asked++;
    }

    /// <summary>Поле ввода закрыли, ничего не меняя.</summary>
    public void Cancel() => _asking = false;

    /// <summary>Закрывает окно.</summary>
    public void Hide()
    {
        _current = null;
        _history.Clear();
    }

    /// <summary>Снимок для компаньона.</summary>
    /// <param name="window">Оформление.</param>
    public WaiterSnapshot Snapshot(WaiterWindowOptions window) =>
        new(_current is not null, _current?.Text ?? string.Empty, _current is null ? 0 : _since, [.. _history], _asking ? _asked : 0, window);
}
