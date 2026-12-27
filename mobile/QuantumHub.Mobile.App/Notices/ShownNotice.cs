// #<UNRV>
using Android.OS;

namespace QuantumHub.Mobile.App;

/// <summary>Постоянное уведомление и когда оно пришло с ПК.</summary>
/// <param name="Notice">Уведомление, каким его прислал плагин.</param>
/// <param name="ReceivedAt">Время по часам телефона, которые идут и во сне, в миллисекундах.</param>
internal sealed record ShownNotice(PhoneNotice Notice, long ReceivedAt)
{
    /// <summary>То же уведомление, но время трека на сейчас: пока плеер был выключен, музыка играла дальше.</summary>
    public PhoneNotice Now
    {
        get
        {
            if (Notice.Media is not { Playing: true } media) return Notice;
            var position = media.PositionSec + (SystemClock.ElapsedRealtime() - ReceivedAt) / 1000d;
            return Notice with { Media = media with { PositionSec = media.DurationSec > 0 ? Math.Min(position, media.DurationSec) : position } };
        }
    }
}
