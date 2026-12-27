// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.AudioDevices;

/// <summary>Методы <c>playback.*</c>: воспроизведение для других плагинов и внешних программ.</summary>
internal sealed class PlaybackService : IDisposable
{
    /// <summary>Больше этого объёма данные не принимаются: запрос не должен съесть память хаба.</summary>
    private const int MaxDataBytes = 32 * 1024 * 1024;

    private readonly PlaybackMixer _mixer = new();

    /// <summary>Подключает методы к шине.</summary>
    /// <param name="bus">Шина плагина.</param>
    public void Register(IHubBus bus)
    {
        bus.Handle("playback.play", async (request, token) =>
        {
            var play = request.Payload.IsEmpty ? null : request.Payload.AsJson<PlayRequest>();
            var settings = new PlaybackSettings(request.Source, Gain(play?.Gain ?? 1), play?.Loop ?? false);
            // Файл открывается и разбирается не на потоке хаба: диск может оказаться медленным.
            var playback = await Task.Run(() => _mixer.Play(Source(play), settings), token);
            return HubPayload.Json(new PlayResponse(playback.Id));
        });
        bus.Handle("playback.stop", (request, _) =>
        {
            var id = request.Payload.IsEmpty ? null : request.Payload.AsJson<StopPlaybackRequest>()?.Id;
            if (string.IsNullOrEmpty(id)) _mixer.StopAll(request.Source);
            else _mixer.Stop(request.Source, id);
            return ValueTask.FromResult(HubPayload.Empty);
        });
        bus.Handle("playback.gain", (request, _) =>
        {
            var change = request.Payload.IsEmpty ? null : request.Payload.AsJson<PlaybackGainRequest>();
            if (change is null) throw Invalid("Нужна громкость gain от 0 до 1.", "A gain from 0 to 1 is required.");
            _mixer.SetGain(request.Source, Gain(change.Gain));
            return ValueTask.FromResult(HubPayload.Empty);
        });
    }

    /// <inheritdoc/>
    public void Dispose() => _mixer.Dispose();

    private static PlaybackSource Source(PlayRequest? play)
    {
        var hasPath = !string.IsNullOrWhiteSpace(play?.Path);
        if (hasPath == !string.IsNullOrWhiteSpace(play?.DataBase64))
            throw Invalid("Нужно ровно одно из полей: path или dataBase64.", "Exactly one of path and dataBase64 is required.");
        return hasPath ? FileSource(play!.Path!) : DataSource(play!.DataBase64!);
    }

    private static PlaybackSource FileSource(string path)
    {
        if (!Path.IsPathFullyQualified(path)) throw Invalid($"Нужен полный путь: {path}", $"A full path is required: {path}");
        if (!File.Exists(path)) throw new HubCallException(StatusCode.NotFound, Loc.T($"Файл не найден: {path}", $"File not found: {path}"));
        return new PlaybackSource(path, () => File.OpenRead(path));
    }

    private static PlaybackSource DataSource(string text)
    {
        byte[] data;
        try
        {
            data = Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            throw Invalid("Данные звука — не корректный base64.", "The sound data is not valid base64.");
        }

        if (data.Length is 0 or > MaxDataBytes)
            throw Invalid($"Данных звука должно быть от 1 до {MaxDataBytes} байт.", $"The sound data must be from 1 to {MaxDataBytes} bytes.");
        return new PlaybackSource(Loc.T($"данные ({data.Length} байт)", $"data ({data.Length} bytes)"), () => new MemoryStream(data, writable: false));
    }

    private static double Gain(double gain) => double.IsFinite(gain)
        ? Math.Clamp(gain, 0, 1)
        : throw Invalid("Громкость должна быть числом.", "The gain must be a number.");

    private static HubCallException Invalid(string russian, string english) => new(StatusCode.InvalidArgument, Loc.T(russian, english));
}
