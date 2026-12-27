// #<UNRV>
namespace QuantumHub.Plugin.Obs;

/// <summary>Тело notify.image. Своя копия: общий с плагином Notifications только JSON.</summary>
/// <param name="Key">Ключ окошка.</param>
/// <param name="ImageBase64">Картинка.</param>
public sealed record PcImage(string Key, string ImageBase64);
