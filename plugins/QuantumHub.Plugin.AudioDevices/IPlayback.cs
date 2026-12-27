// #<UNRV>
namespace QuantumHub.Plugin.AudioDevices;

/// <summary>Запущенный звук.</summary>
internal interface IPlayback
{
    /// <summary>Id для <c>playback.stop</c>.</summary>
    string Id { get; }

    /// <summary>Играет ли ещё. Становится <see langword="false"/>, когда звук доиграл или его остановили.</summary>
    bool IsPlaying { get; }

    /// <summary>Останавливает этот звук. Остальные играют дальше.</summary>
    void Stop();
}
