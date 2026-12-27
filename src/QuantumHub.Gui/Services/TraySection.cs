// #<UNRV>
using QuantumHub.Contracts.Proto;

namespace QuantumHub.Gui.Services;

/// <summary>Подменю одного плагина.</summary>
/// <param name="Title">Имя плагина.</param>
/// <param name="Items">Его видимые пункты по порядку.</param>
public sealed record TraySection(string Title, IReadOnlyList<TrayMenuItem> Items);
