// #<UNRV>
using Android.Content;
using Android.OS;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Замечает, что прошивка заморозила приложение, и сразу проверяет связь: во сне она могла умереть. Часы <see cref="SystemClock.UptimeMillis"/> стоят, пока телефон спит, поэтому
/// большой скачок между двумя проверками значит, что телефон работал, а приложение нет.
/// </summary>
internal static class FreezeWatch
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(5);
    private const long FrozenMs = 8_000;
    /// <summary>Сколько даётся на выбор в настройках.</summary>
    private const long SettingMs = 120_000;

    /// <summary>Следит, пока не отменят.</summary>
    /// <param name="context">Контекст службы.</param>
    /// <param name="token">Отмена.</param>
    public static async Task RunAsync(Context context, CancellationToken token)
    {
        try
        {
            while (true)
            {
                var before = SystemClock.UptimeMillis();
                var at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                await Task.Delay(Step, token);
                if (SystemClock.UptimeMillis() - before < FrozenMs) continue;
                Android.Util.Log.Warn("QuantumHub", "The app was frozen by the system");
                LinkService.Current?.Check();
                // Ограничения не сняты: пусть экран разрешений снова о них напомнит. Пока пользователь ещё выбирает в настройках,
                // приложение тоже успевает заснуть, это не считается.
                if (at - AppStore.PowerSavingOpenedAt(context) > SettingMs) AppStore.SetPowerSavingOpenedAt(context, 0);
            }
        }
        catch (System.OperationCanceledException)
        {
        }
    }
}
