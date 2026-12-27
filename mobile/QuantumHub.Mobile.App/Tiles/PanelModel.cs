// #<UNRV>
namespace QuantumHub.Mobile.App;

/// <summary>Пульт целиком.</summary>
internal sealed record PanelModel(string Title, List<PanelTile> Tiles, double RefreshSeconds = 0);
