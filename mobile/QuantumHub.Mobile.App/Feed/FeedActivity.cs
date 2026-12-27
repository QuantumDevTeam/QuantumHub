// #<UNRV>
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

namespace QuantumHub.Mobile.App;

/// <summary>Последние события. Сюда ведёт тап по уведомлению с ПК: в шторке видно не всё, и оно уже исчезло.</summary>
[Activity(Exported = false, Theme = "@android:style/Theme.DeviceDefault.NoActionBar", LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize)]
public sealed class FeedActivity : Activity
{
    private LinearLayout _list = null!;

    /// <summary>Лента приложения, одна на весь процесс.</summary>
    internal static EventFeed Feed { get; } = new(System.IO.Path.Combine(Application.Context.FilesDir!.AbsolutePath, "events.json"));

    /// <summary>Намерение, которое открывает ленту.</summary>
    /// <param name="context">Откуда.</param>
    internal static PendingIntent? Open(Context context) =>
        PendingIntent.GetActivity(context, 1, new Intent(context, typeof(FeedActivity)).AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop), PendingIntentFlags.Immutable);

    /// <inheritdoc/>
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.SetStatusBarColor(Look.Back);
        Window?.SetNavigationBarColor(Look.Back);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(Dp(16), Dp(40), Dp(16), Dp(16));

        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var back = Look.Text(this, 26, Color.White);
        back.Text = "←";
        back.ContentDescription = Text.T("Назад", "Back");
        back.SetPadding(Dp(4), 0, Dp(16), 0);
        back.Click += (_, _) => Finish();
        header.AddView(back);
        var title = Look.Text(this, 24, Color.White, true);
        title.Text = Text.T("События", "Events");
        header.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        var clear = Look.Text(this, 15, Look.Caption);
        clear.Text = Text.T("Очистить", "Clear");
        clear.SetPadding(Dp(12), Dp(12), Dp(4), Dp(12));
        clear.Click += (_, _) => Feed.Clear();
        header.AddView(clear);
        root.AddView(header);

        _list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _list.SetPadding(0, Dp(16), 0, 0);
        root.AddView(_list);

        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.SetBackgroundColor(Look.Back);
        scroll.AddView(root);
        SetContentView(scroll);
    }

    /// <inheritdoc/>
    protected override void OnResume()
    {
        base.OnResume();
        Feed.Changed += OnChanged;
        Render();
    }

    /// <inheritdoc/>
    protected override void OnPause()
    {
        Feed.Changed -= OnChanged;
        base.OnPause();
    }

    private void OnChanged() => RunOnUiThread(Render);

    private void Render()
    {
        _list.RemoveAllViews();
        var entries = Feed.Entries;
        if (entries.Count == 0)
        {
            var empty = Look.Text(this, 15, Look.Caption);
            empty.Text = Text.T("Пока ничего не было.", "Nothing has happened yet.");
            _list.AddView(empty);
        }

        foreach (var entry in entries)
            _list.AddView(Row(entry), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(8) });
    }

    private LinearLayout Row(FeedEntry entry)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Vertical, Background = Look.Background(this, Look.Tile, 16) };
        row.SetPadding(Dp(16), Dp(12), Dp(16), Dp(12));

        var at = Look.Text(this, 13, Look.Caption);
        var local = entry.At.LocalDateTime;
        at.Text = local.Date == DateTime.Today ? local.ToString("t") : local.ToString("g");
        row.AddView(at);
        var title = Look.Text(this, 17, Color.White, true);
        title.Text = entry.Title;
        row.AddView(title);
        var text = Look.Text(this, 15, Look.Detail);
        text.Show(entry.Text);
        text.SetTextIsSelectable(true);
        row.AddView(text);
        return row;
    }

    private int Dp(int value) => Look.Dp(this, value);
}
