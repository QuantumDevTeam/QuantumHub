// #<UNRV>
using Android.Widget;

namespace QuantumHub.Mobile.App;

/// <summary>Кнопка или просто строки: подпись, крупное значение, подробности.</summary>
internal class ButtonTile : TileView
{
    private readonly ImageView _image;
    private readonly TextView _value;
    private readonly TextView _detail;

    public ButtonTile(ITileHost host) : base(host)
    {
        _image = new ImageView(host.Context) { Visibility = Android.Views.ViewStates.Gone };
        Box.AddView(_image, 0, new LinearLayout.LayoutParams(Dp(32), Dp(32)) { BottomMargin = Dp(8) });
        _value = Look.Text(host.Context, 22, Android.Graphics.Color.White, true);
        _value.SetPadding(0, Dp(4), 0, 0);
        Box.AddView(_value);
        _detail = Look.Text(host.Context, 14, Look.Detail);
        _detail.SetPadding(0, Dp(6), 0, 0);
        _detail.SetLineSpacing(Dp(2), 1);
        Box.AddView(_detail);
        Box.Click += (_, _) => OnClick();
    }

    /// <summary>Нажали на плитку.</summary>
    protected virtual void OnClick() => Press();

    /// <summary>Крупная строка.</summary>
    protected virtual string? Value => Tile.Value;

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        var full = Tile.Size == "full";
        Box.SetMinimumHeight(Dp(full ? 72 : 104));
        Box.Clickable = Tile.Enabled && Tile.Id.Length > 0;
        _value.TextSize = full ? 19 : 22;
        _value.Show(Value);
        _detail.Show(Tile.Detail);
        Host.LoadImage(_image, Tile.Image);
    }
}
