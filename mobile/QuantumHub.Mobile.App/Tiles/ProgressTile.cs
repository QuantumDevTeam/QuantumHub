// #<UNRV>
using Android.Content.Res;
using Android.Graphics;
using Android.Widget;

namespace QuantumHub.Mobile.App;

/// <summary>Полоса со значением: загрузка, заряд, ход работы.</summary>
internal sealed class ProgressTile : TileView
{
    private const int Steps = 1000;
    private readonly TextView _value;
    private readonly ProgressBar _bar;
    private readonly TextView _detail;

    public ProgressTile(ITileHost host) : base(host)
    {
        _value = Look.Text(host.Context, 19, Color.White, true);
        Box.AddView(_value);
        _bar = new ProgressBar(host.Context, null, Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = Steps };
        _bar.ProgressTintList = ColorStateList.ValueOf(Color.Rgb(0x6C, 0x92, 0xFF));
        Box.AddView(_bar, new LinearLayout.LayoutParams(Android.Views.ViewGroup.LayoutParams.MatchParent, Dp(12)) { TopMargin = Dp(8) });
        _detail = Look.Text(host.Context, 14, Look.Detail);
        Box.AddView(_detail);
    }

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        _value.Show(Tile.Value);
        _detail.Show(Tile.Detail);
        _bar.SetProgress(Tile.Max > Tile.Min ? (int)Math.Clamp((Tile.Number - Tile.Min) / (Tile.Max - Tile.Min) * Steps, 0, Steps) : 0, true);
    }
}
