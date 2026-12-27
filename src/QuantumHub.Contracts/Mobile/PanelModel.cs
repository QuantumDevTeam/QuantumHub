// #<UNRV>
namespace QuantumHub.Contracts.Mobile;

/// <summary>Пульт целиком: ответ panel.get.</summary>
/// <param name="Title">Заголовок.</param>
/// <param name="Tiles">Плитки по порядку.</param>
/// <param name="RefreshSeconds">Как часто открытому пульту спрашивать самому, если об изменениях некому сообщить. Ноль — только по событию.</param>
public sealed record PanelModel(string Title, IReadOnlyList<PanelTile> Tiles, double RefreshSeconds = 0);
