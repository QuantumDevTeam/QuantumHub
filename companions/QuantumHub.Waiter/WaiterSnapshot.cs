// #<UNRV>
namespace QuantumHub.Waiter;

/// <summary>Прошлый текст. Копия записи из плагина: общий только формат JSON.</summary>
public sealed record WaiterEntry(long UnixMs, string Text);

/// <summary>Оформление окна.</summary>
public sealed record WaiterWindowOptions(bool Clock, bool Elapsed, bool Text, bool History, bool Topmost, string Picture);

/// <summary>Снимок состояния, который присылает плагин.</summary>
public sealed record WaiterSnapshot(bool Visible, string Text, long SinceUnixMs, List<WaiterEntry> History, int Asking, WaiterWindowOptions Window);
