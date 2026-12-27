using System.Text.Json.Nodes;

namespace QuantumHub.Plugin.Discord.Presence;

/// <summary>Что отправить в Discord для одного Client ID.</summary>
/// <param name="AppId">Чей это показ.</param>
/// <param name="Activity">Активность.</param>
public sealed record PresenceOutput(string AppId, JsonObject Activity);

/// <summary>Что решает пользователь: какие аппы показывать и сколько.</summary>
public interface IPresencePolicy
{
    /// <summary>Не выключен ли апп.</summary>
    /// <param name="app">Апп.</param>
    bool IsEnabled(PresenceApp app);

    /// <summary>Сколько показывать апп, пока на его позиции ждут другие.</summary>
    /// <param name="app">Апп.</param>
    TimeSpan DurationOf(PresenceApp app);
}

/// <summary>
/// Конвейер: на каждой позиции свой круг из аппов, которым есть что показать. Апп держит позицию своё время, потом её
/// получает следующий по порядку регистрации. Если показывать больше некому, апп остаётся. Часы приходят снаружи,
/// поэтому класс ничего не знает ни о таймерах, ни о Discord.
/// </summary>
public sealed class PresenceConveyor
{
    /// <summary>Меньше Discord всё равно не успеет показать: он сам ограничивает частоту обновлений.</summary>
    public static readonly TimeSpan MinDuration = TimeSpan.FromSeconds(5);

    private sealed record Turn(string Id, long Order, DateTimeOffset Since);

    private readonly Dictionary<PresenceSlot, Turn> _turns = [];

    /// <summary>Сколько показывать апп с учётом нижней границы.</summary>
    /// <param name="policy">Настройки пользователя.</param>
    /// <param name="app">Апп.</param>
    public static TimeSpan DurationOf(IPresencePolicy policy, PresenceApp app)
    {
        var duration = policy.DurationOf(app);
        return duration < MinDuration ? MinDuration : duration;
    }

    /// <summary>Сдвигает очереди к моменту <paramref name="now"/>.</summary>
    /// <param name="apps">Все аппы.</param>
    /// <param name="policy">Настройки пользователя.</param>
    /// <param name="now">Текущее время.</param>
    /// <returns>Кто сейчас на каждой занятой позиции.</returns>
    public IReadOnlyDictionary<PresenceSlot, PresenceApp> Advance(IReadOnlyList<PresenceApp> apps, IPresencePolicy policy, DateTimeOffset now)
    {
        var result = new Dictionary<PresenceSlot, PresenceApp>();
        foreach (var slot in PresenceSlots.All)
        {
            var queue = apps.Where(app => app.Slot == slot && app.Activity is not null && policy.IsEnabled(app)).OrderBy(app => app.Order).ToList();
            if (queue.Count == 0)
            {
                _turns.Remove(slot);
                continue;
            }

            result[slot] = Pick(slot, queue, policy, now);
        }

        return result;
    }

    /// <summary>Когда апп получил позицию.</summary>
    /// <param name="slot">Позиция.</param>
    /// <returns>Время или <see langword="null"/>, если позиция свободна.</returns>
    public DateTimeOffset? Since(PresenceSlot slot) => _turns.TryGetValue(slot, out var turn) ? turn.Since : null;

    private PresenceApp Pick(PresenceSlot slot, List<PresenceApp> queue, IPresencePolicy policy, DateTimeOffset now)
    {
        if (!_turns.TryGetValue(slot, out var turn)) return Start(slot, queue[0], now);

        var current = queue.Find(app => app.Id == turn.Id);
        if (current is not null && (queue.Count == 1 || now - turn.Since < DurationOf(policy, current))) return current;

        // Текущий ушёл или отработал своё: позицию получает следующий за ним, даже если его самого уже нет в очереди.
        var next = queue.Find(app => app.Order > turn.Order) ?? queue[0];
        return Start(slot, next, now);
    }

    private PresenceApp Start(PresenceSlot slot, PresenceApp app, DateTimeOffset now)
    {
        _turns[slot] = new Turn(app.Id, app.Order, now);
        return app;
    }

    /// <summary>
    /// Переводит позиции в команды Discord. Одно соединение с Discord держит одну активность, поэтому если два аппа на
    /// разных позициях делят Client ID, виден тот, чья позиция выше в списке.
    /// </summary>
    /// <param name="showing">Кто на каких позициях.</param>
    /// <returns>Апп и его активность для каждого Client ID, поле type в активности выставлено по позиции.</returns>
    public static IReadOnlyDictionary<string, PresenceOutput> ToActivities(IReadOnlyDictionary<PresenceSlot, PresenceApp> showing)
    {
        var result = new Dictionary<string, PresenceOutput>();
        foreach (var slot in PresenceSlots.All)
        {
            if (!showing.TryGetValue(slot, out var app) || result.ContainsKey(app.ClientId)) continue;

            var activity = app.Activity!.DeepClone().AsObject();
            activity["type"] = (int)slot;
            result[app.ClientId] = new PresenceOutput(app.Id, activity);
        }

        return result;
    }
}
