// #<UNRV>
namespace QuantumHub.Plugin.Activity;

/// <summary>
/// Решает, когда сообщать о новом заголовке. Некоторые программы меняют его десятки раз в секунду, поэтому
/// между сообщениями выдерживается пауза, но последний заголовок не теряется. Чистая логика: время передаётся снаружи.
/// </summary>
/// <param name="pause">Наименьшая пауза между сообщениями об одном окне.</param>
public sealed class TitleTracker(TimeSpan pause)
{
    private string _title = string.Empty;
    private TimeSpan? _reported;

    /// <summary>Начинает следить за другим окном. Первая смена его заголовка сообщается сразу.</summary>
    /// <param name="title">Заголовок, который уже известен.</param>
    public void Reset(string title)
    {
        _title = title;
        _reported = null;
    }

    /// <summary>Сравнивает заголовок с последним, о котором сообщили.</summary>
    /// <param name="title">Заголовок сейчас.</param>
    /// <param name="now">Время по любым часам, которые не идут назад.</param>
    /// <returns>
    /// Ноль, если пора сообщить. Больше нуля, если рано: через это время заголовок надо проверить снова.
    /// <see langword="null"/>, если ничего не изменилось.
    /// </returns>
    public TimeSpan? Check(string title, TimeSpan now)
    {
        if (title == _title) return null;
        if (_reported + pause - now is { } wait && wait > TimeSpan.Zero) return wait;

        _title = title;
        _reported = now;
        return TimeSpan.Zero;
    }
}
