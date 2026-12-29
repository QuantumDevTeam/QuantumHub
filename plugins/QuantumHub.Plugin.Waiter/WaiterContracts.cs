// #<UNRV>
namespace QuantumHub.Plugin.Waiter;

/// <summary>Текст и время, когда он появился.</summary>
/// <param name="UnixMs">Когда поставили.</param>
/// <param name="Text">Текст.</param>
public sealed record WaiterEntry(long UnixMs, string Text);

/// <summary>Оформление окна из настроек.</summary>
/// <param name="Clock">Показывать часы.</param>
/// <param name="Elapsed">Показывать, сколько прошло.</param>
/// <param name="Text">Показывать текст.</param>
/// <param name="History">Показывать прошлые тексты.</param>
/// <param name="Topmost">Держать поверх окон.</param>
/// <param name="Picture">Путь к картинке, пусто — встроенная.</param>
public sealed record WaiterWindowOptions(bool Clock, bool Elapsed, bool Text, bool History, bool Topmost, string Picture);

/// <summary>Всё, что нужно компаньону, чтобы нарисовать окно и поле ввода.</summary>
/// <param name="Visible">Открыто ли окно.</param>
/// <param name="Text">Текущий текст.</param>
/// <param name="SinceUnixMs">Когда окно открыли.</param>
/// <param name="History">Прошлые тексты, новые первыми.</param>
/// <param name="Asking">Номер просьбы ввести текст, 0 — поле ввода закрыто. Новый номер снова выводит поле вперёд.</param>
/// <param name="Window">Оформление.</param>
public sealed record WaiterSnapshot(bool Visible, string Text, long SinceUnixMs, IReadOnlyList<WaiterEntry> History, int Asking, WaiterWindowOptions Window);
