// #<UNRV>
using Android.Content.Res;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

namespace QuantumHub.Mobile.App;

/// <summary>Переключатель. Нажимается вся плитка, не только рычажок.</summary>
internal sealed class ToggleTile : TileView
{
    private readonly TextView _value;
    private readonly TextView _detail;
    private readonly Switch _switch;

    public ToggleTile(ITileHost host) : base(host)
    {
        var row = new LinearLayout(host.Context) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        _value = Look.Text(host.Context, 19, Color.White, true);
        row.AddView(_value, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        // Рычажок только показывает: иначе он менял бы состояние раньше, чем ответит ПК.
        _switch = new Switch(host.Context) { Clickable = false, Focusable = false };
        _switch.TrackTintList = new ColorStateList([[Android.Resource.Attribute.StateChecked], []], [Look.Accent, Look.Caption]);
        _switch.ThumbTintList = ColorStateList.ValueOf(Color.White);
        row.AddView(_switch);
        Box.AddView(row);
        _detail = Look.Text(host.Context, 14, Look.Detail);
        Box.AddView(_detail);
        Box.Click += (_, _) =>
        {
            if (!Tile.Enabled) return;
            _switch.Checked = !_switch.Checked;
            Press(_switch.Checked ? "true" : "false");
        };
    }

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        _value.Text = Tile.Value;
        _detail.Show(Tile.Detail);
        _switch.Checked = Tile.Checked;
        Box.ContentDescription = $"{Tile.Caption}. {Tile.Value}";
    }
}
