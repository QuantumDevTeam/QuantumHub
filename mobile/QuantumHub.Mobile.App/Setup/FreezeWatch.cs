// #<UNRV>
using Android.Content;
using Android.OS;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Замечает, что прошивка заморозила приложение. Часы <see cref="SystemClock.UptimeMillis"/> стоят, пока телефон спит, поэтому
/// большой скачок между двумя проверками значит, что телефон работал, а приложение нет.
/// </summary>
internal static class FreezeWatch
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(5);
    private const long FrozenMs = 30_000;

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
                await Task.Delay(Step, token);
                if (SystemClock.UptimeMillis() - before < FrozenMs) continue;
                Android.Util.Log.Warn("QuantumHub", "The app was frozen by the system");
                // Значит, автозапуск не включён или не помог: пусть экран разрешений снова о нём напомнит.
                AppStore.SetAutoStartOpened(context, false);
            }
        }
        catch (System.OperationCanceledException)
        {
        }
    }
}
