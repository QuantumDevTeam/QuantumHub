// #<UNRV>
using System.Security.Cryptography;

namespace QuantumHub.Plugin.Music;

/// <summary>
/// Обложка текущего трека. Плееры отдают её позже названия, а в первые мгновения вместо неё бывает обложка прошлого трека. Поэтому текст
/// обложку не ждёт, а она ещё некоторое время перечитывается.
/// </summary>
/// <param name="read">Читает обложку приложения по его id.</param>
/// <param name="arrived">Долгое чтение закончилось: пора вызвать <see cref="UpdateAsync"/> снова.</param>
/// <param name="time">Часы.</param>
public sealed class TrackCover(Func<string, Task<byte[]?>> read, Action arrived, TimeProvider time)
{
    /// <summary>Сколько ждать обложку, прежде чем показать трек без неё.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(150);
    /// <summary>Сколько после смены трека обложка ещё может появиться или смениться.</summary>
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(10);
    /// <summary>Через сколько прежняя картинка перестаёт быть подозрительной: у трека она действительно та же.</summary>
    private static readonly TimeSpan SameAfter = TimeSpan.FromSeconds(3);

    private MediaSession? _track;
    private DateTimeOffset _since;
    private Task<byte[]?>? _reading;
    private byte[]? _old;

    /// <summary>Файл картинки или <see langword="null"/>.</summary>
    public byte[]? Image { get; private set; }

    /// <summary>Имя картинки. У другой картинки оно другое, поэтому по нему её можно запоминать.</summary>
    public string? Id { get; private set; }

    /// <summary>Картинки ещё нет, но она может появиться.</summary>
    public bool IsPending => _track is not null && Image is null && time.GetUtcNow() - _since < Window;

    /// <summary>Обновляет обложку.</summary>
    /// <param name="track">Текущий трек или <see langword="null"/>.</param>
    /// <returns><see langword="true"/>, если картинка появилась или сменилась у того же трека.</returns>
    public async Task<bool> UpdateAsync(MediaSession? track)
    {
        var fresh = track?.AppId != _track?.AppId || track?.Title != _track?.Title || track?.Artist != _track?.Artist;
        if (fresh)
        {
            var sameAlbum = track is { Album.Length: > 0 } && track.Album == _track?.Album && track.AppId == _track.AppId;
            _old = sameAlbum ? null : Image ?? _old;
            _since = time.GetUtcNow();
            _reading = null;
            Set(null);
        }

        _track = track;
        var age = time.GetUtcNow() - _since;
        if (track is null || (age > Window && _reading is null)) return false;

        if (_reading is null)
        {
            _reading = read(track.AppId);
            await Task.WhenAny(_reading, Task.Delay(Grace));
            if (!_reading.IsCompleted) _ = _reading.ContinueWith(_ => arrived(), TaskScheduler.Default);
        }

        if (!_reading.IsCompleted) return false;
        var reading = _reading;
        _reading = null;
        var image = await reading;
        if (image is not { Length: > 0 } || Same(image, Image) || (age < SameAfter && Same(image, _old))) return false;

        Set(image);
        return !fresh;
    }

    private void Set(byte[]? image)
    {
        Image = image;
        Id = image is null ? null : Convert.ToHexStringLower(SHA256.HashData(image))[..16];
    }

    private static bool Same(byte[] image, byte[]? other) => other is not null && image.AsSpan().SequenceEqual(other);
}
