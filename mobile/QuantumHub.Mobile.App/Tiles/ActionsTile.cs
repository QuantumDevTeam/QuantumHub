// #<UNRV>
using Android.Views;
using Android.Widget;

namespace QuantumHub.Mobile.App;

/// <summary>Ряд кнопок под подписью. Выбранная подсвечена.</summary>
internal sealed class ActionsTile : TileView
{
    private readonly TextView _value;
    private readonly OptionRow _row;

    public ActionsTile(ITileHost host) : base(host)
    {
        _value = Look.Text(host.Context, 19, Android.Graphics.Color.White, true);
        Box.AddView(_value);
        _row = new OptionRow(host, Press);
        Box.AddView(_row.View, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(8) });
    }

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        _value.Show(Tile.Value);
        _row.Update(Tile.Options, Tile.Enabled);
    }
}
