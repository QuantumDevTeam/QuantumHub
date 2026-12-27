// #<UNRV>
namespace QuantumHub.Plugin.MobileAudio;

/// <summary>Всё, что пульт показывает. Записи — свои копии ответов других плагинов: общий у них только JSON.</summary>
/// <param name="Volume">Громкость системы.</param>
/// <param name="Sessions">Приложения со звуком.</param>
/// <param name="Devices">Устройства.</param>
/// <param name="Current">Устройства по умолчанию.</param>
public sealed record AudioState(AudioState.SystemVolume Volume, IReadOnlyList<AudioState.Session> Sessions, AudioState.DeviceList Devices, AudioState.Defaults Current)
{
    /// <summary>Громкость системы.</summary>
    /// <param name="Level">От 0 до 1.</param>
    /// <param name="Muted">Выключен ли звук.</param>
    /// <param name="Available">Есть ли устройство вывода.</param>
    public sealed record SystemVolume(double Level, bool Muted, bool Available);

    /// <summary>Приложение со звуком.</summary>
    /// <param name="Process">Имя процесса.</param>
    /// <param name="Volume">От 0 до 1.</param>
    public sealed record Session(string Process, double Volume);

    /// <summary>Устройство.</summary>
    /// <param name="Id">Id.</param>
    /// <param name="Name">Название.</param>
    public sealed record Device(string Id, string Name);

    /// <summary>Все устройства.</summary>
    /// <param name="Playback">Вывод.</param>
    /// <param name="Recording">Микрофоны.</param>
    public sealed record DeviceList(IReadOnlyList<Device> Playback, IReadOnlyList<Device> Recording);

    /// <summary>Устройства по умолчанию.</summary>
    /// <param name="Playback">Вывод.</param>
    /// <param name="Recording">Микрофон.</param>
    public sealed record Defaults(Device? Playback, Device? Recording);
}
