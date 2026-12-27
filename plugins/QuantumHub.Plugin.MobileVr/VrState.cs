// #<UNRV>
namespace QuantumHub.Plugin.MobileVr;

/// <summary>Ответ session.get. Своя копия: общий с VR Switcher только JSON.</summary>
/// <param name="Active">Идёт ли сессия VR.</param>
/// <param name="Preset">Пресет гарнитуры.</param>
/// <param name="OnHeadset">Звук сейчас в шлеме.</param>
/// <param name="Status">Состояние словами.</param>
public sealed record VrState(bool Active, string Preset, bool OnHeadset, string Status)
{
    /// <summary>Ответ sleep.get плагина Pico Sleep Mode.</summary>
    /// <param name="Enabled">Не даём ли шлему заснуть.</param>
    /// <param name="Status">Состояние словами.</param>
    public sealed record Sleep(bool Enabled, string Status);
}
