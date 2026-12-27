// #<UNRV>
namespace QuantumHub.Plugin.Obs;

/// <summary>Тело notify.display. Своя копия: общий с плагином Notifications только JSON.</summary>
/// <param name="Request">Что показать.</param>
/// <param name="DurationMs">Сколько показывать.</param>
public sealed record PcNotification(PcNotification.Content Request, int DurationMs)
{
    /// <summary>Содержимое окошка.</summary>
    /// <param name="Key">Ключ окошка.</param>
    /// <param name="Title">Заголовок.</param>
    /// <param name="Subtitle">Вторая строка.</param>
    /// <param name="ImageBase64">Картинка.</param>
    /// <param name="Capture">Режим скрытия от записи, который попросил сам плагин.</param>
    /// <param name="ImagePending">Картинка придёт позже.</param>
    public sealed record Content(string? Key, string Title, string? Subtitle, string? ImageBase64, string? Capture, bool ImagePending = false);
}
