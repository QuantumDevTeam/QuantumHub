// #<UNRV>
namespace QuantumHub.Mobile.App;

/// <summary>Какой пульт показывает виджет.</summary>
/// <param name="Owner">Id плагина на ПК.</param>
/// <param name="Id">Id пульта у этого плагина.</param>
/// <param name="Title">Название.</param>
/// <param name="Icon">Иконка из хранилища ПК.</param>
internal sealed record WidgetPanel(string Owner, string Id, string Title, string? Icon = null);
