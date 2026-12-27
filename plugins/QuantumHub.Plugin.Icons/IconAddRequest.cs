// #<UNRV>
namespace QuantumHub.Plugin.Icons;

/// <summary>Запрос <c>icons.add</c>: положить картинку в хранилище.</summary>
/// <param name="Path">Полный путь к .png, .svg, .ico, .jpg, .bmp или .gif.</param>
public sealed record IconAddRequest(string Path);
