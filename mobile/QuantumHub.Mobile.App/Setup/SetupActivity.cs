// #<UNRV>
using Android.App;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

namespace QuantumHub.Mobile.App;

/// <summary>Экран разрешений: что нужно приложению, зачем и выдано ли.</summary>
[Activity(Exported = false, Theme = "@android:style/Theme.DeviceDefault.NoActionBar", LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize)]
public sealed class SetupActivity : Activity
{
    private static readonly Color Good = Color.Rgb(0x4C, 0xC3, 0x7A);
    private LinearLayout _list = null!;

    /// <inheritdoc/>
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.SetStatusBarColor(Look.Back);
        Window?.SetNavigationBarColor(Look.Back);
        AppStore.SetSetupShown(this);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(Dp(16), Dp(48), Dp(16), Dp(24));
        var title = Look.Text(this, 24, Color.White, true);
        title.Text = Text.T("Разрешения", "Permissions");
        root.AddView(title);
        var hint = Look.Text(this, 15, Look.Caption);
        hint.Text = Text.T("Нажми на пункт, чтобы разрешить. Камера и звук нужны, только если будешь показывать их на ПК.",
            "Tap an item to allow it. Camera and sound are needed only to show them on the PC.");
        hint.SetPadding(0, Dp(6), 0, Dp(16));
        root.AddView(hint);

        _list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.AddView(_list);

        var done = new Button(this) { Text = Text.T("Готово", "Done"), TextSize = 16, StateListAnimator = null };
        done.SetAllCaps(false);
        done.SetTextColor(Color.White);
        done.Background = Look.Background(this, Look.Accent, 24);
        done.Click += (_, _) => Finish();
        root.AddView(done, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(48)) { TopMargin = Dp(8) });

        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.SetBackgroundColor(Look.Back);
        scroll.AddView(root);
        SetContentView(scroll);
    }

    /// <inheritdoc/>
    protected override void OnResume()
    {
        base.OnResume();
        // Сюда возвращаются из настроек, и состояние могло поменяться.
        Render();
    }

    /// <inheritdoc/>
    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (permissions.Length > 0 && grantResults[0] != Permission.Granted && !ShouldShowRequestPermissionRationale(permissions[0]))
            SetupSteps.OpenAppSettings(this);
        Render();
    }

    private void Render()
    {
        _list.RemoveAllViews();
        foreach (var step in SetupSteps.For(this))
            _list.AddView(Row(step), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(8) });
    }

    private LinearLayout Row(SetupStep step)
    {
        var done = step.IsDone();
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal, Background = Look.Background(this, Look.Tile, 16) };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(16), Dp(14), Dp(16), Dp(14));

        var texts = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var title = Look.Text(this, 17, Color.White, true);
        title.Text = step.Title;
        texts.AddView(title);
        var hint = Look.Text(this, 14, Look.Detail);
        hint.Text = step.Hint;
        hint.SetPadding(0, Dp(2), 0, 0);
        texts.AddView(hint);
        row.AddView(texts, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1) { RightMargin = Dp(12) });

        var state = Look.Text(this, 15, done ? Good : step.Required ? Color.White : Look.Caption, true);
        state.Text = done ? "✓" : Text.T("Разрешить", "Allow");
        state.ContentDescription = done ? Text.T("Разрешено", "Allowed") : state.Text;
        row.AddView(state);
        row.Click += (_, _) => step.Ask(this);
        return row;
    }

    private int Dp(int value) => Look.Dp(this, value);
}
