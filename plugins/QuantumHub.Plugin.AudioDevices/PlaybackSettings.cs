// #<UNRV>
namespace QuantumHub.Plugin.AudioDevices;

/// <summary>Настройки одного воспроизведения.</summary>
/// <param name="Owner">Кто попросил. Останавливать звук и менять громкость может только он.</param>
/// <param name="Gain">Громкость этого звука от 0 до 1. Громкость владельца применяется отдельно.</param>
/// <param name="Loop">Повторять до остановки.</param>
internal sealed record PlaybackSettings(string Owner, double Gain, bool Loop);
