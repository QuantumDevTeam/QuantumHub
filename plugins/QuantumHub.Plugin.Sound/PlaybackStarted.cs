// #<UNRV>
namespace QuantumHub.Plugin.Sound;

/// <summary>Ответ <c>playback.play</c> от Audio Devices.</summary>
/// <param name="Id">Id запущенного звука.</param>
internal sealed record PlaybackStarted(string Id);
