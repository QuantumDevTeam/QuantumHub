using System.Text.Json.Nodes;

namespace QuantumHub.Plugin.Discord.Presence;

/// <summary>
/// Крутит конвейер: раз в <see cref="Tick"/> и сразу при любом изменении в реестре сдвигает очереди и отдаёт результат
/// в <see cref="IPresenceSink"/>. Сам ничего не решает и с Discord не говорит, только связывает части.
/// </summary>
/// <param name="registry">Аппы.</param>
/// <param name="policy">Настройки пользователя.</param>
/// <param name="sink">Куда отдавать показ.</param>
/// <param name="time">Часы.</param>
/// <param name="enabled">Включён ли показ вообще.</param>
public sealed class PresenceService(PresenceRegistry registry, IPresencePolicy policy, IPresenceSink sink, TimeProvider time, Func<bool> enabled)
{
    /// <summary>Как часто проверять, не пора ли сменить апп.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private readonly Lock _gate = new();
    private readonly PresenceConveyor _conveyor = new();
    private TaskCompletionSource _wake = NewSignal();
    private PresenceSnapshot _snapshot = new(true, [], []);

    /// <summary>Реестр аппов.</summary>
    public PresenceRegistry Registry => registry;

    /// <summary>Последний снимок.</summary>
    public PresenceSnapshot Snapshot
    {
        get
        {
            lock (_gate) return _snapshot;
        }
    }

    /// <summary>
    /// Снимок изменился. Аргумент <see langword="true"/>, если изменилось что-то кроме обратного отсчёта: отсчёт меняется
    /// каждую секунду, и рассылать его всем подписчикам незачем.
    /// </summary>
    public event Action<bool>? Changed;

    /// <summary>Просит пересчитать всё прямо сейчас, не дожидаясь тика.</summary>
    public void Wake() => Volatile.Read(ref _wake).TrySetResult();

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Работает, пока не отменён <paramref name="token"/>, а потом убирает всё из Discord.</summary>
    /// <param name="token">Отмена.</param>
    public async Task RunAsync(CancellationToken token)
    {
        registry.Changed += Wake;
        try
        {
            while (!token.IsCancellationRequested)
            {
                // Сигнал берётся до шага: просьба, пришедшая во время шага, не потеряется.
                var wake = Volatile.Read(ref _wake);
                await StepAsync(token);
                await Task.WhenAny(Task.Delay(Tick, time, token), wake.Task);
                if (wake.Task.IsCompleted) Interlocked.CompareExchange(ref _wake, NewSignal(), wake);
                token.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException)
        {
            // Плагин останавливается.
        }
        finally
        {
            registry.Changed -= Wake;
            await sink.DisposeAsync();
        }
    }

    /// <summary>Один шаг конвейера.</summary>
    /// <param name="token">Отмена.</param>
    public async Task StepAsync(CancellationToken token)
    {
        var apps = registry.Snapshot();
        var on = enabled();
        var now = time.GetUtcNow();
        IReadOnlyDictionary<PresenceSlot, PresenceApp> showing;
        lock (_gate) showing = on ? _conveyor.Advance(apps, policy, now) : new Dictionary<PresenceSlot, PresenceApp>();

        var outputs = PresenceConveyor.ToActivities(showing);
        await sink.ApplyAsync(outputs.ToDictionary(pair => pair.Key, pair => pair.Value.Activity), token);

        var visible = outputs.Values.Select(output => output.AppId).ToHashSet();
        var views = apps.Select(app => new PresenceAppView(
            app.Id, app.Owner, app.Name, app.ClientId, PresenceSlots.Name(app.Slot),
            policy.IsEnabled(app), app.Activity is not null, visible.Contains(app.Id),
            PresenceConveyor.DurationOf(policy, app).TotalSeconds, app.Duration?.TotalSeconds,
            visible.Contains(app.Id) ? sink.StatusOf(app.ClientId) : string.Empty,
            Text(app.Activity, "details"), Text(app.Activity, "state"))).ToList();

        var slots = new List<PresenceSlotView>();
        foreach (var (slot, current) in showing.OrderBy(pair => pair.Key))
        {
            var waiting = apps.Where(app => app.Slot == slot && app.Id != current.Id && app.Activity is not null && policy.IsEnabled(app))
                .OrderBy(app => app.Order > current.Order ? 0 : 1).ThenBy(app => app.Order).Select(app => app.Id).ToList();
            double? remaining = null;
            lock (_gate)
            {
                if (waiting.Count > 0 && _conveyor.Since(slot) is { } since)
                    remaining = Math.Max(0, Math.Ceiling((since + PresenceConveyor.DurationOf(policy, current) - now).TotalSeconds));
            }

            slots.Add(new PresenceSlotView(PresenceSlots.Name(slot), current.Id, remaining, waiting));
        }

        var next = new PresenceSnapshot(on, views, slots);
        bool structural;
        lock (_gate)
        {
            if (Same(_snapshot, next)) return;
            structural = !Same(WithoutCountdown(_snapshot), WithoutCountdown(next));
            _snapshot = next;
        }

        Changed?.Invoke(structural);
    }

    private static PresenceSnapshot WithoutCountdown(PresenceSnapshot snapshot) =>
        snapshot with { Slots = snapshot.Slots.Select(slot => slot with { RemainingSeconds = null }).ToList() };

    private static string? Text(JsonObject? activity, string field) =>
        activity?[field] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>
    /// Записи сравниваются по значению, а списки внутри них нет. JSON для этого не годится: стандартные настройки
    /// System.Text.Json навсегда кешируют типы плагина и не дают выгрузить его сборку.
    /// </summary>
    private static bool Same(PresenceSnapshot a, PresenceSnapshot b) =>
        a.Enabled == b.Enabled
        && a.Apps.SequenceEqual(b.Apps)
        && a.Slots.Count == b.Slots.Count
        && a.Slots.Zip(b.Slots).All(pair =>
            (pair.First.Slot, pair.First.Current, pair.First.RemainingSeconds) == (pair.Second.Slot, pair.Second.Current, pair.Second.RemainingSeconds)
            && pair.First.Waiting.SequenceEqual(pair.Second.Waiting));
}
