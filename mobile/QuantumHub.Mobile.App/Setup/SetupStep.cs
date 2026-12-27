// #<UNRV>
using Android.App;

namespace QuantumHub.Mobile.App;

/// <summary>Одно разрешение на экране <see cref="SetupActivity"/>.</summary>
/// <param name="Title">Название.</param>
/// <param name="Hint">Зачем оно нужно.</param>
/// <param name="Required">Без него связь или уведомления не работают. Остальное нужно отдельным функциям.</param>
/// <param name="IsDone">Выдано ли сейчас.</param>
/// <param name="Ask">Показывает системный запрос или нужный экран настроек.</param>
internal sealed record SetupStep(string Title, string Hint, bool Required, Func<bool> IsDone, Action<Activity> Ask);
