// #<UNRV>
namespace QuantumHub.Plugin.Obs;

/// <summary>Трек из player.current. Своя копия: общий с плагином Music только JSON.</summary>
/// <param name="Title">Название.</param>
/// <param name="Artist">Исполнитель.</param>
/// <param name="Album">Альбом.</param>
/// <param name="State">playing, paused или другое.</param>
/// <param name="PositionSec">Где сейчас трек.</param>
/// <param name="DurationSec">Длина.</param>
/// <param name="Cover">Имя обложки или <see langword="null"/>. У другой картинки оно другое, иначе страница показала бы старую из памяти.</param>
public sealed record Track(string Title, string Artist, string Album, string State, double PositionSec, double DurationSec, string? Cover = null)
{
    /// <summary>Играет ли.</summary>
    public bool Playing => State == "playing";
}
