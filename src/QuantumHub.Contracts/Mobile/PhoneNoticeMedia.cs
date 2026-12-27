// #<UNRV>
namespace QuantumHub.Contracts.Mobile;

/// <summary>Делает уведомление музыкальным: телефон покажет его плеером с полосой времени, как у своих приложений.</summary>
/// <param name="PositionSec">Где сейчас трек.</param>
/// <param name="DurationSec">Длина трека.</param>
/// <param name="Playing">Играет ли: время идёт на телефоне само.</param>
/// <remarks>Кнопки у такого уведомления всегда одни: в событии придёт "play", "pause", "next" или "previous".</remarks>
public sealed record PhoneNoticeMedia(double PositionSec, double DurationSec, bool Playing);
