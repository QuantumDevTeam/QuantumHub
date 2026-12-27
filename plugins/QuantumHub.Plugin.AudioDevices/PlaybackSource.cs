// #<UNRV>
namespace QuantumHub.Plugin.AudioDevices;

/// <summary>Что играть.</summary>
/// <param name="Name">Имя для сообщений об ошибках.</param>
/// <param name="Open">Открывает поток со звуковым файлом. Поток закрывает проигрыватель.</param>
internal sealed record PlaybackSource(string Name, Func<Stream> Open);
