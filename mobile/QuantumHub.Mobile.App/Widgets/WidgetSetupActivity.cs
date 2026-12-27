// #<UNRV>
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using QuantumHub.Mobile.Protocol;
using Orientation = Android.Widget.Orientation;

namespace QuantumHub.Mobile.App;

/// <summary>Выбор пульта для виджета. Открывается, когда виджет ставят, и из его настройки.</summary>
[Activity(Name = "com.quantumdevteam.quantumhub.WidgetSetupActivity", Exported = true, Theme = "@android:style/Theme.DeviceDefault.NoActionBar", ExcludeFromRecents = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetConfigure])]
public sealed class WidgetSetupActivity : Activity
{
    private static readonly TimeSpan LinkTimeout = TimeSpan.FromSeconds(10);
    private int _widget;
    private LinearLayout _list = null!;
    private TextView _state = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _widget = Intent?.GetIntExtra(AppWidgetManager.ExtraAppwidgetId, AppWidgetManager.InvalidAppwidgetId) ?? AppWidgetManager.InvalidAppwidgetId;
        // Вышли без выбора: лаунчер не должен оставлять пустой виджет.
        SetResult(Result.Canceled, Reply());
        if (!WidgetHost.Ids(this, typeof(PanelWidget)).Contains(_widget))
        {
            Finish();
            return;
        }

        Window?.SetStatusBarColor(Look.Back);
        Window?.SetNavigationBarColor(Look.Back);
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(Look.Dp(this, 16), Look.Dp(this, 48), Look.Dp(this, 16), Look.Dp(this, 16));
        root.AddView(Look.Text(this, 24, Color.White, strong: true));
        ((TextView)root.GetChildAt(0)!).Text = Text.T("Какой пульт показать?", "Which remote to show?");
        _state = Look.Text(this, 15, Look.Caption);
        _state.Text = Text.T("Спрашиваю у ПК…", "Asking the PC…");
        _state.SetPadding(0, Look.Dp(this, 8), 0, Look.Dp(this, 8));
        root.AddView(_state);
        _list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.AddView(_list);

        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.SetBackgroundColor(Look.Back);
        scroll.AddView(root);
        SetContentView(scroll);
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (AppStore.Hub(this) is not null && LinkService.Current is null) LinkService.Start(this);
        try
        {
            var service = await LinkService.WaitConnectedAsync(LinkTimeout);
            var panels = service is null ? null : (await Task.Run(() => service.CallHubAsync("panels.list"))).AsJson<List<WidgetPanel>>();
            if (IsFinishing || IsDestroyed) return;
            _state.Show(panels switch
            {
                null => Text.T("Нет связи с ПК. Открой QuantumHub, подключись и попробуй снова.", "No link to the PC. Open QuantumHub, connect and try again."),
                [] => Text.T("На ПК нет плагинов с пультами.", "The PC has no plugins with remotes."),
                _ => null,
            });
            foreach (var panel in panels ?? []) AddPanel(panel);
        }
        catch (LinkException ex)
        {
            if (!IsDestroyed) _state.Show(ex.Message);
        }
    }

    private void AddPanel(WidgetPanel panel)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal, Clickable = true };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Look.Dp(this, 16), Look.Dp(this, 14), Look.Dp(this, 16), Look.Dp(this, 14));
        row.Background = Look.Background(this, Look.Tile, 16);
        var icon = new ImageView(this);
        row.AddView(icon, new LinearLayout.LayoutParams(Look.Dp(this, 28), Look.Dp(this, 28)) { RightMargin = Look.Dp(this, 14) });
        var title = Look.Text(this, 17, Color.White);
        title.Text = panel.Title;
        row.AddView(title);
        row.Click += (_, _) => Choose(panel);
        _list.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Look.Dp(this, 8) });
        if (!string.IsNullOrEmpty(panel.Icon)) _ = SetIconAsync(icon, panel);
    }

    private static async Task SetIconAsync(ImageView view, WidgetPanel panel) =>
        view.SetImageBitmap(await PanelImages.LoadAsync(panel.Owner, panel.Id, panel.Icon!));

    private void Choose(WidgetPanel panel)
    {
        AppStore.SaveWidget(this, _widget, panel);
        PanelWidget.Refresh(this, [_widget]);
        SetResult(Result.Ok, Reply());
        Finish();
    }

    private Intent Reply() => new Intent().PutExtra(AppWidgetManager.ExtraAppwidgetId, _widget);
}
