// #<UNRV>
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

    /// <summary>Следит, пока не отменят.</summary>
    /// <param name="token">Отмена.</param>
    public static async Task RunAsync(CancellationToken token)
    {
        try
        {
            while (true)
            {
                var before = SystemClock.UptimeMillis();
                await Task.Delay(Step, token);
                if (SystemClock.UptimeMillis() - before < FrozenMs) continue;
                Android.Util.Log.Warn("QuantumHub", "The app was frozen by the system");
                LinkService.Current?.Check();
            }
        }
        catch (System.OperationCanceledException)
        {
        }
    }
}
