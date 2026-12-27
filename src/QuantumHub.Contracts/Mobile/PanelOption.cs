// #<UNRV>
namespace QuantumHub.Contracts.Mobile;

/// <summary>Кнопка в плитке или вариант выбора.</summary>
/// <param name="Id">Что придёт в значении нажатия.</param>
/// <param name="Title">Надпись.</param>
/// <param name="Active">Выбран ли сейчас.</param>
/// <param name="Icon">Значок вместо надписи: "play", "pause", "next", "previous", "stop" или "mic". Телефон рисует их сам.</param>
public sealed record PanelOption(string Id, string Title, bool Active = false, string? Icon = null);
