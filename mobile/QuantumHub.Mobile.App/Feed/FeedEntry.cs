// #<UNRV>
namespace QuantumHub.Mobile.App;

/// <summary>Одно событие в ленте.</summary>
/// <param name="At">Когда случилось.</param>
/// <param name="Title">Главное.</param>
/// <param name="Text">Подробность.</param>
/// <param name="Key">Чьё это уведомление. Новое с тем же ключом заменяет прежнее, как в шторке.</param>
internal sealed record FeedEntry(DateTimeOffset At, string Title, string? Text = null, string? Key = null);
