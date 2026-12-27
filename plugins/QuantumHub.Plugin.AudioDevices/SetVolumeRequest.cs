// #<UNRV>
namespace QuantumHub.Plugin.AudioDevices;

/// <summary>Запрос volume.set. Пустое поле не меняется.</summary>
/// <param name="Level">Громкость от 0 до 1.</param>
/// <param name="Muted">Выключить ли звук.</param>
public sealed record SetVolumeRequest(double? Level, bool? Muted);
