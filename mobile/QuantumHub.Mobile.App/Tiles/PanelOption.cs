// #<UNRV>
namespace QuantumHub.Mobile.App;

/// <summary>Кнопка плитки или вариант выбора, как их прислал ПК.</summary>
internal sealed record PanelOption(string Id, string Title, bool Active = false, string? Icon = null);
