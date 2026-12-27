// #<UNRV>
namespace QuantumHub.Plugin.MobileMusic;

/// <summary>Трек из player.current. Своя копия: общий с плагином Music только JSON.</summary>
/// <param name="Title">Название.</param>
/// <param name="Artist">Исполнитель.</param>
/// <param name="Album">Альбом.</param>
/// <param name="State">playing, paused или другое.</param>
/// <param name="PositionSec">Где сейчас трек.</param>
/// <param name="DurationSec">Длина.</param>
/// <param name="HasThumbnail">Есть ли обложка.</param>
public sealed record Track(string Title, string Artist, string Album, string State, double PositionSec, double DurationSec, bool HasThumbnail)
{
    /// <summary>Играет ли.</summary>
    public bool Playing => State == "playing";

    /// <summary>Имя картинки. Телефон помнит картинки по имени, поэтому у каждого трека оно своё.</summary>
    public string? Cover => HasThumbnail ? $"cover/{Artist}/{Album}/{Title}" : null;
}
