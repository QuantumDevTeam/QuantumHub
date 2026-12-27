// #<UNRV>
using QuantumHub.Contracts.Mobile;

namespace QuantumHub.Plugin.MobileNotify;

/// <summary>Тело notify.display. Своя копия: общий с плагином Notifications только JSON.</summary>
/// <param name="Request">Что показать.</param>
/// <param name="Source">Какой плагин попросил.</param>
public sealed record PcNotification(PcNotification.Content Request, string? Source)
{
    /// <summary>Содержимое окошка.</summary>
    /// <param name="Key">Ключ окошка.</param>
    /// <param name="Title">Заголовок.</param>
    /// <param name="Subtitle">Вторая строка.</param>
    /// <param name="ImageBase64">Картинка.</param>
    /// <param name="Actions">Кнопки.</param>
    public sealed record Content(string? Key, string Title, string? Subtitle, string? ImageBase64, IReadOnlyList<Button>? Actions);

    /// <summary>Кнопка окошка.</summary>
    /// <param name="Id">Id.</param>
    /// <param name="Label">Надпись.</param>
    public sealed record Button(string Id, string Label);

    /// <summary>Уведомление для телефона.</summary>
    /// <param name="id">Id, если у окошка нет своего ключа.</param>
    public PhoneNotice ToPhone(string id) => new(string.IsNullOrEmpty(Request.Key) ? id : Request.Key, Request.Title, Request.Subtitle, Request.ImageBase64,
        [.. (Request.Actions ?? []).Select(action => new PhoneNoticeAction(action.Id, action.Label))]);
}
