// #<UNRV>
using QuantumHub.Contracts.Bus;

namespace QuantumHub.Contracts.Plugin;

/// <summary>
/// Решает, прятать ли окна плагина от записи экрана. Режим хранит сам плагин в своей настройке, а запущена ли программа записи, говорит
/// возможность <c>obs.studio</c>. Без неё режим <see cref="WithObs"/> ничего не прячет.
/// </summary>
/// <remarks>В манифесте нужна зависимость <c>{ "capability": "obs.studio", "optional": true, "when": "lazy" }</c>.</remarks>
/// <param name="context">Контекст плагина.</param>
/// <param name="changed">Вызывается, когда программа записи запустилась или закрылась.</param>
public sealed class CaptureGuard(IPluginContext context, Action changed) : IDisposable
{
    /// <summary>Не прятать.</summary>
    public const string Never = "never";
    /// <summary>Прятать всегда.</summary>
    public const string Always = "always";
    /// <summary>Прятать, пока запущена программа записи.</summary>
    public const string WithObs = "obs";

    /// <summary>Кто знает о программе записи.</summary>
    public const string Target = "cap:obs.studio";
    /// <summary>Метод, который отдаёт её состояние.</summary>
    public const string StateMethod = "obs.state";
    /// <summary>Топик смены состояния. Тело то же, что у <see cref="StateMethod"/>.</summary>
    public const string ChangedTopic = "obs.changed";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private IDisposable? _subscription;
    private volatile bool _running;

    /// <summary>Запущена ли программа записи.</summary>
    public bool ObsRunning => _running;

    /// <summary>Прятать ли окно прямо сейчас.</summary>
    /// <param name="mode">Режим из настройки. Незнакомый ничего не прячет.</param>
    public bool Hides(string? mode) => mode == Always || mode == WithObs && _running;

    /// <summary>Начинает следить. Ответа плагина не ждёт: он может запуститься и позже, тогда сообщит о себе сам.</summary>
    /// <param name="token">Отмена подписки.</param>
    public async Task StartAsync(CancellationToken token)
    {
        _subscription = await context.Bus.SubscribeAsync(ChangedTopic, e => Apply(e.Payload), token);
        _ = ReadAsync();
    }

    /// <inheritdoc/>
    public void Dispose() => _subscription?.Dispose();

    private async Task ReadAsync()
    {
        try
        {
            Apply(await context.Bus.CallAsync(Target, StateMethod, timeout: Timeout));
        }
        catch (Exception ex) when (ex is HubCallException or TimeoutException or OperationCanceledException or ObjectDisposedException)
        {
            // Плагина OBS нет или он ещё не запущен.
        }
    }

    private void Apply(HubPayload payload)
    {
        var running = payload.AsJson<ObsState>()?.Running == true;
        if (running == _running) return;
        _running = running;
        changed();
    }
}
