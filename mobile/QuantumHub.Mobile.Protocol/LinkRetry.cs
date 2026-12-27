// #<UNRV>
namespace QuantumHub.Mobile.Protocol;

/// <summary>
/// Паузы между попытками подключиться. Пока сеть есть, паузы растут до <see cref="Limit"/>, без сети попытки редкие,
/// чтобы не тратить батарею. <see cref="Wake"/> прерывает паузу: сеть появилась или пользователь нажал кнопку.
/// </summary>
public sealed class LinkRetry
{
    private readonly Lock _gate = new();
    private TaskCompletionSource _wake = NewSignal();
    private TimeSpan _next;

    /// <summary>Первая пауза.</summary>
    public TimeSpan First { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>Самая длинная пауза, пока сеть есть: ПК могли только что включить.</summary>
    public TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Пауза без Wi-Fi. Совсем не пробовать нельзя: ПК бывает подключён к точке доступа самого телефона.</summary>
    public TimeSpan Offline { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Есть ли сеть, в которой может быть ПК.</summary>
    public bool HasNetwork { get; set; }

    /// <summary>Связь установлена: следующая пауза снова будет короткой.</summary>
    public void Reset()
    {
        lock (_gate) _next = First;
    }

    /// <summary>Прерывает паузу. Если её сейчас нет, пропускает следующую.</summary>
    public void Wake()
    {
        lock (_gate)
        {
            _next = First;
            _wake.TrySetResult();
        }
    }

    /// <summary>Ждёт следующей попытки.</summary>
    /// <param name="token">Отмена.</param>
    /// <exception cref="OperationCanceledException">Ожидание отменили.</exception>
    public async Task WaitAsync(CancellationToken token)
    {
        Task wake;
        TimeSpan pause;
        lock (_gate)
        {
            if (_next < First) _next = First;
            pause = HasNetwork ? _next : Offline;
            _next = _next * 2 < Limit ? _next * 2 : Limit;
            wake = _wake.Task;
        }

        try
        {
            await wake.WaitAsync(pause, token);
        }
        catch (TimeoutException)
        {
            return;
        }

        lock (_gate) _wake = NewSignal();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
