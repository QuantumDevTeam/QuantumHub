// #<UNRV>
namespace QuantumHub.Contracts.Mobile;

/// <summary>Тело события mobile.notice.pressed: на телефоне нажали кнопку уведомления.</summary>
/// <param name="Owner">Чьё это уведомление: id плагина.</param>
/// <param name="Id">Id уведомления.</param>
/// <param name="Action">Id кнопки, а при нажатии на само уведомление — "open".</param>
/// <param name="Device">Id телефона.</param>
public sealed record PhoneNoticePress(string Owner, string Id, string Action, string Device);
