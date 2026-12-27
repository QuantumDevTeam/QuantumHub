// #<UNRV>
using System.Globalization;
using Android.Content.Res;
using Android.Graphics;
using Android.OS;
using Android.Widget;

namespace QuantumHub.Mobile.App;

/// <summary>Ползунок. Пока его двигают, значение уходит на ПК несколько раз в секунду, а то, что приходит с ПК, его не трогает.</summary>
internal sealed class SliderTile : TileView
{
    /// <summary>Делений на шкале: SeekBar понимает только целые числа.</summary>
    private const int Steps = 1000;
    /// <summary>Не чаще: иначе сеть забьётся старыми значениями.</summary>
    private const long SendEveryMs = 120;
    /// <summary>Сколько после отпускания не верить ответам: они могли уйти с ПК до последнего значения.</summary>
    private const long SettleMs = 700;

    private readonly TextView _value;
    private readonly SeekBar _bar;
    private bool _touching;
    private long _sentAt;
    private long _releasedAt;

    public SliderTile(ITileHost host) : base(host)
    {
        _value = Look.Text(host.Context, 19, Color.White, true);
        Box.AddView(_value);
        _bar = new SeekBar(host.Context) { Max = Steps };
        _bar.ProgressTintList = _bar.ThumbTintList = ColorStateList.ValueOf(Color.Rgb(0x6C, 0x92, 0xFF));
        Box.AddView(_bar, new LinearLayout.LayoutParams(Android.Views.ViewGroup.LayoutParams.MatchParent, Dp(36)) { TopMargin = Dp(4) });
        _bar.StartTrackingTouch += (_, _) => _touching = true;
        _bar.ProgressChanged += (_, e) =>
        {
            if (e.FromUser) Moved(false);
        };
        _bar.StopTrackingTouch += (_, _) =>
        {
            _touching = false;
            _releasedAt = SystemClock.ElapsedRealtime();
            Moved(true);
        };
    }

    private double Current => Tile.Min + (Tile.Max - Tile.Min) * _bar.Progress / Steps;

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        _bar.Enabled = Tile.Enabled;
        _bar.ContentDescription = Tile.Caption;
        if (_touching || SystemClock.ElapsedRealtime() - _releasedAt < SettleMs) return;

        _value.Text = Tile.Value;
        _bar.Progress = Tile.Max > Tile.Min ? (int)Math.Round((Tile.Number - Tile.Min) / (Tile.Max - Tile.Min) * Steps) : 0;
    }

    private void Moved(bool final)
    {
        var text = Current.ToString(Tile.Max - Tile.Min >= 20 ? "0" : "0.##", CultureInfo.InvariantCulture);
        _value.Text = text + Tile.Unit;
        var now = SystemClock.ElapsedRealtime();
        if (!final && now - _sentAt < SendEveryMs) return;
        _sentAt = now;
        Press(text);
    }
}
