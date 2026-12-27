// #<UNRV>
namespace QuantumHub.Mobile.App;

/// <summary>Заголовок раздела: одна подпись без фона.</summary>
internal sealed class HeaderTile : TileView
{
    public HeaderTile(ITileHost host) : base(host, false) => Box.SetPadding(Dp(4), Dp(8), 0, 0);

    /// <inheritdoc/>
    protected override bool HasBackground => false;

    /// <inheritdoc/>
    protected override void OnUpdate() { }
}
