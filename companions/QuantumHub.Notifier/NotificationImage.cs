// #<UNRV>
namespace QuantumHub.Notifier;

/// <summary>Картинка для окошка, которое уже на экране. Копия записи из плагина.</summary>
/// <param name="Key">Ключ окошка.</param>
/// <param name="ImageBase64">Картинка в base64.</param>
public sealed record NotificationImage(string Key, string ImageBase64);
