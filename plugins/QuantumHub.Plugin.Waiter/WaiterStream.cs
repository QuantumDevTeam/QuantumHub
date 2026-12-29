// #<UNRV>
using QuantumHub.Contracts.Bus;

namespace QuantumHub.Plugin.Waiter;

/// <summary>Что плагину нужно от remote.state: копия полей Discord Remote.</summary>
/// <param name="Channel">Голосовой канал или <see langword="null"/>.</param>
/// <param name="Streaming">Идёт ли демка, <see langword="null"/> — неизвестно.</param>
/// <param name="StreamPid">Какую игру показывает.</param>
public sealed record StreamInfo(object? Channel, bool? Streaming, int? StreamPid);

/// <summary>Показывает окно в демке Discord через Discord Remote и возвращает всё обратно.</summary>
/// <param name="call">Вызов discord.remote: метод и тело.</param>
/// <param name="log">Журнал.</param>
/// <param name="delay">Пауза. Меняется в тестах.</param>
public sealed class WaiterStream(Func<string, HubPayload, Task<HubPayload>> call, Action<string> log, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    /// <summary>Новую программу Discord замечает не сразу, а команда о незнакомой выключает демку. Поэтому сначала ждём.</summary>
    private static readonly TimeSpan Notice = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(3);
    private const int Attempts = 3;

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly Lock _gate = new();
    private CancellationTokenSource? _stop;
    private Task _entering = Task.CompletedTask;
    private int? _shown;
    private int? _previous;

    /// <summary>Начинает показывать окно. Не ждёт: Discord нужно время.</summary>
    /// <param name="pid">Процесс окна.</param>
    /// <param name="replace">Можно ли заменить идущую демку.</param>
    /// <param name="start">Можно ли начать новую.</param>
    /// <returns>Задача всей работы, для тестов.</returns>
    public Task Enter(int pid, bool replace, bool start)
    {
        lock (_gate)
        {
            if (!replace && !start || !_entering.IsCompleted || _shown is not null) return _entering;
            _stop = new CancellationTokenSource();
            return _entering = EnterAsync(pid, replace, start, _stop.Token);
        }
    }

    private async Task EnterAsync(int pid, bool replace, bool start, CancellationToken token)
    {
        try
        {
            await _delay(Notice, token);
            var info = await ReadAsync();
            if (info?.Channel is null || info.Streaming is not { } streaming || !(streaming ? replace : start)) return;

            _previous = streaming ? info.StreamPid : null;
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    // С этого момента демка может быть нашей, даже если ждать ответа уже некому.
                    _shown = pid;
                    await call("stream.start", HubPayload.Json(new { pid }));
                    return;
                }
                catch (HubCallException ex) when (attempt < Attempts)
                {
                    log(ex.Message);
                    await _delay(Retry, token);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Окно закрыли раньше.
        }
        catch (Exception ex) when (ex is HubCallException or TimeoutException)
        {
            log(ex.Message);
        }
    }

    /// <summary>Окно закрывается: возвращает прежнюю игру или выключает демку. Чужую демку не трогает.</summary>
    public async Task LeaveAsync()
    {
        Task entering;
        lock (_gate)
        {
            _stop?.Cancel();
            entering = _entering;
        }

        await entering;
        if (_shown is not { } pid) return;
        _shown = null;
        try
        {
            if (await ReadAsync() is not { Streaming: true } info || info.StreamPid != pid) return;
            if (_previous is { } previous) await call("stream.start", HubPayload.Json(new { pid = previous }));
            else await call("stream.stop", HubPayload.Empty);
        }
        catch (Exception ex) when (ex is HubCallException or TimeoutException)
        {
            log(ex.Message);
        }
    }

    /// <summary>Плагин останавливается: ждать больше нечего.</summary>
    public void Forget()
    {
        lock (_gate) _stop?.Cancel();
    }

    private async Task<StreamInfo?> ReadAsync() => (await call("remote.state", HubPayload.Empty)).AsJson<StreamInfo>();
}
