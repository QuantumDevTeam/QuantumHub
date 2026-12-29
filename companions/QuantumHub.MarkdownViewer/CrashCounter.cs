// #<UNRV>
namespace QuantumHub.MarkdownViewer;

/// <summary>Решает, поднимать ли упавший браузер ещё раз.</summary>
internal sealed class CrashCounter
{
    private const int Allowed = 3;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Queue<DateTime> _times = new();

    /// <summary>Отмечает падение.</summary>
    /// <param name="now">Когда упал.</param>
    /// <returns><see langword="false"/>, если за последнюю минуту падений слишком много. После этого счёт идёт заново.</returns>
    public bool Add(DateTime now)
    {
        while (_times.TryPeek(out var first) && now - first > Window) _times.Dequeue();
        _times.Enqueue(now);
        if (_times.Count <= Allowed) return true;
        _times.Clear();
        return false;
    }
}
