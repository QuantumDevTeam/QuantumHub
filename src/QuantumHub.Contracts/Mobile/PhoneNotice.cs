// #<UNRV>
namespace QuantumHub.Contracts.Mobile;

/// <summary>Уведомление на телефоне: запрос notices.show возможности mobile.link.</summary>
/// <param name="Id">Id у этого плагина. Уведомление с тем же id обновится.</param>
/// <param name="Title">Заголовок.</param>
/// <param name="Text">Текст.</param>
/// <param name="ImageBase64">Картинка: png или jpeg.</param>
/// <param name="Actions">Кнопки, до трёх.</param>
/// <param name="Progress">Полоса от 0 до 1.</param>
/// <param name="Ongoing">Живёт, пока плагин его не уберёт, и появится на телефоне, который подключился позже. Обычное показывается один раз.</param>
/// <param name="Silent">Без звука.</param>
/// <param name="Media">Плеер вместо обычного вида.</param>
/// <param name="Device">Id телефона. Пусто — все.</param>
public sealed record PhoneNotice(string Id, string Title, string? Text = null, string? ImageBase64 = null, IReadOnlyList<PhoneNoticeAction>? Actions = null,
    double? Progress = null, bool Ongoing = false, bool Silent = false, PhoneNoticeMedia? Media = null, string? Device = null);
