// #<UNRV>
using Android.Views;
using Android.Widget;

namespace QuantumHub.Mobile.App;

/// <summary>Большая картинка с подписью. Нажимается, если у плитки есть id.</summary>
internal sealed class ImageTile : TileView
{
    private readonly ImageView _image;
    private readonly TextView _detail;

    public ImageTile(ITileHost host) : base(host)
    {
        _image = new ImageView(host.Context);
        _image.SetAdjustViewBounds(true);
        _image.SetMaxHeight(Dp(320));
        Box.AddView(_image, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(6) });
        _detail = Look.Text(host.Context, 14, Look.Detail);
        Box.AddView(_detail);
        Box.Click += (_, _) => Press();
    }

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        _detail.Show(string.IsNullOrEmpty(Tile.Value) ? Tile.Detail : Tile.Value);
        Host.LoadImage(_image, Tile.Image);
    }
}
