// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Sound;

/// <summary>Системный бип. Прервать его нечем.</summary>
internal static class SystemBeep
{
    /// <summary>Пищит и ждёт конца писка.</summary>
    /// <param name="frequency">Частота в герцах.</param>
    /// <param name="durationMs">Длительность в миллисекундах.</param>
    /// <param name="token">Отмена до начала.</param>
    public static async Task PlayAsync(int frequency, int durationMs, CancellationToken token)
    {
        try
        {
            // Console.Beep держит поток до конца писка, поэтому уводим его с потока хаба.
            await Task.Run(() => Console.Beep(frequency, durationMs), token);
        }
        catch (PlatformNotSupportedException)
        {
            throw new HubCallException(StatusCode.FailedPrecondition,
                Loc.T("Системный бип на этой системе недоступен.", "The system beep is not available on this system."));
        }
    }
}
