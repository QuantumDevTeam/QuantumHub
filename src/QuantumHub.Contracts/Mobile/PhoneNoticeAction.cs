// #<UNRV>
namespace QuantumHub.Contracts.Mobile;

/// <summary>Кнопка уведомления на телефоне.</summary>
/// <param name="Id">Что придёт в событии mobile.notice.pressed.</param>
/// <param name="Title">Надпись.</param>
public sealed record PhoneNoticeAction(string Id, string Title);
