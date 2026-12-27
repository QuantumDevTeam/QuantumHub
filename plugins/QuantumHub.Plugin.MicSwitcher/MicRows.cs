// #<UNRV>
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.MicSwitcher;

/// <summary>Микрофоны как строки списка на странице.</summary>
public static class MicRows
{
    /// <summary>Собирает строки. У микрофона, который не слушается, вместо шкалы причина.</summary>
    /// <param name="mics">Микрофоны.</param>
    /// <param name="threshold">Порог от 0 до 1.</param>
    public static IEnumerable<UiItem> From(IEnumerable<MicState> mics, double threshold) => mics.Select(mic => new UiItem(mic.Id, mic.Name)
    {
        Icon = "E720",
        Selected = mic.IsDefault,
        Clickable = true,
        Level = mic.Listening ? Math.Round(mic.Peak, 2) : null,
        Mark = mic.Listening ? threshold : null,
        Detail = mic.Listening ? null : Reason(mic),
    });

    private static string Reason(MicState mic) => mic.Excluded switch
    {
        MicFilter.Bluetooth => Loc.T("Bluetooth, не слушается, чтобы не портить звук", "Bluetooth, not listened to so the sound stays good"),
        MicFilter.Blacklisted => Loc.T("в чёрном списке", "on the blacklist"),
        MicFilter.NotWhitelisted => Loc.T("нет в белом списке", "not on the whitelist"),
        _ => Loc.T("не слушается", "not listened to"),
    };
}
