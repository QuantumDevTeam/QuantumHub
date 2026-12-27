// #<UNRV>
namespace QuantumHub.Mobile.App;

/// <summary>Кнопка на плитке виджета.</summary>
/// <param name="Value">Что уйдёт на ПК значением нажатия.</param>
/// <param name="Title">Надпись.</param>
/// <param name="Icon">Рисунок вместо надписи.</param>
/// <param name="Active">Выбрана ли сейчас.</param>
internal sealed record WidgetButton(string Value, string Title, string? Icon = null, bool Active = false);
