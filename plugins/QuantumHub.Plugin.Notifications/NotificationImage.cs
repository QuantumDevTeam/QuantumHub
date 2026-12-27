// #<UNRV>
namespace QuantumHub.Plugin.Notifications;

/// <summary>Запрос notify.image и тело одноимённого события: картинка для окошка, которое уже на экране.</summary>
/// <param name="Key">Ключ окошка.</param>
/// <param name="ImageBase64">Картинка в base64.</param>
public sealed record NotificationImage(string Key, string ImageBase64);
