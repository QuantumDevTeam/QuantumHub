// #<UNRV>
namespace QuantumHub.Plugin.Sound;

/// <summary>Проверенный источник звука, готовый для <c>playback.play</c>. Заполнен либо путь, либо данные.</summary>
/// <param name="Name">Имя для журнала и ответа.</param>
/// <param name="Path">Полный путь к файлу.</param>
/// <param name="DataBase64">Звуковой файл в base64, без префикса.</param>
public sealed record SoundSource(string Name, string? Path = null, string? DataBase64 = null);
