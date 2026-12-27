// #<UNRV>
using Android.Content.Res;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

namespace QuantumHub.Mobile.App;

/// <summary>Трек: обложка, название, исполнитель, время и кнопки. Время идёт на телефоне само, ПК сообщает только о переменах.</summary>
internal sealed class MediaTile : TileView
{
    private const int TickMs = 500;
    private readonly ImageView _cover;
    private readonly TextView _title;
    private readonly TextView _artist;
    private readonly ProgressBar _bar;
    private readonly TextView _position;
    private readonly TextView _duration;
    private readonly LinearLayout _times;
    private readonly OptionRow _row;
    private readonly Handler _timer = new(Looper.MainLooper!);
    private long _updatedAt;

    public MediaTile(ITileHost host) : base(host)
    {
        var context = host.Context;
        _cover = new ImageView(context) { ClipToOutline = true, OutlineProvider = ViewOutlineProvider.Background };
        _cover.Background = Look.Background(context, Look.Control, 14);
        _cover.SetScaleType(ImageView.ScaleType.CenterCrop);
        // Квадрат во всю ширину: обложка здесь главное.
        Box.AddView(_cover, 0, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(300)) { BottomMargin = Dp(14) });

        _title = Look.Text(context, 21, Color.White, true);
        _title.SetMaxLines(2);
        _title.Ellipsize = TextUtils.TruncateAt.End;
        Box.AddView(_title);
        _artist = Look.Text(context, 16, Look.Detail);
        _artist.SetPadding(0, Dp(2), 0, Dp(10));
        Box.AddView(_artist);

        _bar = new ProgressBar(context, null, Android.Resource.Attribute.ProgressBarStyleHorizontal);
        _bar.ProgressTintList = ColorStateList.ValueOf(Color.White);
        Box.AddView(_bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(10)));
        _times = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        _position = Look.Text(context, 13, Look.Caption);
        _times.AddView(_position, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        _duration = Look.Text(context, 13, Look.Caption);
        _times.AddView(_duration);
        Box.AddView(_times);

        _row = new OptionRow(host, Press);
        Box.AddView(_row.View, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(12) });
    }

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        _updatedAt = SystemClock.ElapsedRealtime();
        _title.Show(Tile.Value);
        _artist.Show(Tile.Detail);
        // Обложка приходит позже названия. Место под неё есть всегда, поэтому пульт не прыгает.
        Host.LoadImage(_cover, Tile.Image);
        _cover.Visibility = ViewStates.Visible;
        _bar.Visibility = _times.Visibility = Tile.DurationSec > 0 ? ViewStates.Visible : ViewStates.Gone;
        _bar.Max = Math.Max(1, (int)Tile.DurationSec);
        _duration.Text = Time(Tile.DurationSec);
        _row.Update(Tile.Options, Tile.Enabled);
        Tick();
    }

    /// <inheritdoc/>
    public override void Stop() => _timer.RemoveCallbacksAndMessages(null);

    private void Tick()
    {
        _timer.RemoveCallbacksAndMessages(null);
        var passed = Tile.Playing ? (SystemClock.ElapsedRealtime() - _updatedAt) / 1000d : 0;
        var position = Math.Clamp(Tile.PositionSec + passed, 0, Math.Max(0, Tile.DurationSec));
        _bar.Progress = (int)position;
        _position.Text = Time(position);
        if (Tile.Playing && Tile.DurationSec > 0) _timer.PostDelayed(Tick, TickMs);
    }

    private static string Time(double seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }
}
