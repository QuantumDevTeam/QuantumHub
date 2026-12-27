using System.Text.Json;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using QuantumHub.Mobile.Protocol;
using Orientation = Android.Widget.Orientation;

namespace QuantumHub.Mobile.App;

/// <summary>Плитка пульта, как её прислал плагин на ПК.</summary>
internal sealed record PanelTile(string Id, string Caption, string Value, string? Detail, string Tone = "normal", bool Enabled = true, string Size = "half");

/// <summary>Пульт целиком.</summary>
internal sealed record PanelModel(string Title, List<PanelTile> Tiles);

/// <summary>
/// Пульт плагина с ПК: плитки как на панели SteamVR. Что на плитках и что делает нажатие, решает плагин; телефон только
/// рисует и пересылает нажатия. Пульт перерисовывается, когда плагин сообщает, что он поменялся.
/// </summary>
[Activity(Exported = false, Theme = "@android:style/Theme.DeviceDefault.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize)]
public sealed class PanelActivity : Activity
{
    public const string OwnerExtra = "owner";
    public const string IdExtra = "id";
    public const string TitleExtra = "title";

    private static readonly Color Back = Color.Rgb(0x16, 0x17, 0x1C);
    private static readonly Color TileColor = Color.Rgb(0x23, 0x26, 0x2E);
    private static readonly Color AccentColor = Color.Rgb(0x2B, 0x5B, 0xE6);
    private static readonly Color DangerColor = Color.Rgb(0xB0, 0x3A, 0x48);
    private static readonly Color Caption = Color.Rgb(0xA8, 0xAB, 0xB5);

    private string _owner = string.Empty;
    private string _id = string.Empty;
    private LinearLayout _tiles = null!;
    private TextView _title = null!;
    private TextView _error = null!;
    private int _loading;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _owner = Intent?.GetStringExtra(OwnerExtra) ?? string.Empty;
        _id = Intent?.GetStringExtra(IdExtra) ?? string.Empty;
        Window?.SetStatusBarColor(Back);
        Window?.SetNavigationBarColor(Back);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(Dp(16), Dp(40), Dp(16), Dp(16));
        root.SetBackgroundColor(Back);

        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var back = new TextView(this) { Text = "←", TextSize = 26 };
        back.SetTextColor(Color.White);
        back.SetPadding(Dp(4), 0, Dp(16), 0);
        back.Click += (_, _) => Finish();
        header.AddView(back);
        _title = new TextView(this) { Text = Intent?.GetStringExtra(TitleExtra) ?? string.Empty, TextSize = 24 };
        _title.SetTextColor(Color.White);
        _title.Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        header.AddView(_title);
        root.AddView(header);

        _error = new TextView(this) { TextSize = 14, Visibility = ViewStates.Gone };
        _error.SetTextColor(DangerColor);
        _error.SetPadding(0, Dp(12), 0, 0);
        root.AddView(_error);

        _tiles = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _tiles.SetPadding(0, Dp(16), 0, 0);
        root.AddView(_tiles);

        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.SetBackgroundColor(Back);
        scroll.AddView(root);
        SetContentView(scroll);
    }

    protected override void OnResume()
    {
        base.OnResume();
        LinkService.HubEvent += OnHubEvent;
        _ = LoadAsync();
    }

    protected override void OnPause()
    {
        LinkService.HubEvent -= OnHubEvent;
        base.OnPause();
    }

    private void OnHubEvent(string topic, LinkPayload payload)
    {
        if (topic != "panel.changed") return;
        var changed = payload.AsJson<JsonElement>();
        if (changed.TryGetProperty("owner", out var owner) && owner.GetString() == _owner &&
            changed.TryGetProperty("id", out var id) && id.GetString() == _id)
            RunOnUiThread(() => _ = LoadAsync());
    }

    private async Task LoadAsync()
    {
        // Несколько «поменялся» подряд — одна загрузка.
        if (Interlocked.Exchange(ref _loading, 1) == 1) return;
        try
        {
            var service = LinkService.Current ?? throw new LinkException(Protocol.Proto.LinkStatus.LinkError, Text.T("Нет связи с ПК", "No link to the PC"));
            var reply = await Task.Run(() => service.CallHubAsync("panel.get", new { owner = _owner, id = _id }));
            var panel = reply.AsJson<PanelModel>();
            if (panel is null) return;
            _error.Visibility = ViewStates.Gone;
            if (panel.Title.Length > 0) _title.Text = panel.Title;
            Render(panel.Tiles);
        }
        catch (LinkException ex)
        {
            _error.Text = ex.Message;
            _error.Visibility = ViewStates.Visible;
        }
        finally
        {
            Interlocked.Exchange(ref _loading, 0);
        }
    }

    /// <summary>Половинные плитки встают парами, целые — по одной в строку.</summary>
    private void Render(List<PanelTile> tiles)
    {
        _tiles.RemoveAllViews();
        LinearLayout? row = null;
        foreach (var tile in tiles)
        {
            if (tile.Size == "full" || row is null || row.ChildCount >= 2)
            {
                row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                _tiles.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(10) });
            }
            var view = Tile(tile);
            row.AddView(view, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1)
            {
                RightMargin = tile.Size == "full" ? 0 : Dp(5),
                LeftMargin = tile.Size == "full" || row.ChildCount == 0 ? 0 : Dp(5),
            });
            if (tile.Size == "full") row = null;
        }

        // Одинокая половинка в конце не должна растягиваться на всю ширину.
        if (row is { ChildCount: 1 } && tiles.Count > 0 && tiles[^1].Size != "full")
            row.AddView(new View(this), new LinearLayout.LayoutParams(0, 1, 1) { LeftMargin = Dp(5) });
    }

    private View Tile(PanelTile tile)
    {
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        box.SetPadding(Dp(16), Dp(14), Dp(16), Dp(16));
        box.SetMinimumHeight(Dp(tile.Size == "full" ? 72 : 104));
        var color = tile.Tone switch { "accent" => AccentColor, "danger" => DangerColor, _ => TileColor };
        var shape = new GradientDrawable();
        shape.SetColor(color);
        shape.SetCornerRadius(Dp(16));
        box.Background = new RippleDrawable(Android.Content.Res.ColorStateList.ValueOf(Color.Argb(0x40, 255, 255, 255)), shape, null);
        box.Alpha = tile.Enabled ? 1f : 0.5f;

        var caption = new TextView(this) { Text = tile.Caption, TextSize = 13 };
        caption.SetTextColor(tile.Tone == "normal" ? Caption : Color.Argb(0xD0, 255, 255, 255));
        box.AddView(caption);

        var value = new TextView(this) { Text = tile.Value, TextSize = tile.Size == "full" ? 19 : 22 };
        value.SetTextColor(Color.White);
        value.Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        value.SetPadding(0, Dp(4), 0, 0);
        box.AddView(value);

        if (!string.IsNullOrEmpty(tile.Detail))
        {
            var detail = new TextView(this) { Text = tile.Detail, TextSize = 14 };
            detail.SetTextColor(Color.Argb(0xE0, 0xE6, 0xE8, 0xEE));
            detail.SetPadding(0, Dp(6), 0, 0);
            detail.SetLineSpacing(Dp(2), 1);
            box.AddView(detail);
        }

        if (tile.Enabled && tile.Id.Length > 0)
        {
            box.Clickable = true;
            box.Click += async (_, _) => await PressAsync(tile);
        }
        return box;
    }

    private async Task PressAsync(PanelTile tile)
    {
        try
        {
            var service = LinkService.Current ?? throw new LinkException(Protocol.Proto.LinkStatus.LinkError, Text.T("Нет связи с ПК", "No link to the PC"));
            var reply = await Task.Run(() => service.CallHubAsync("panel.press", new { owner = _owner, id = _id, tile = tile.Id }));
            if (!reply.IsEmpty && reply.AsJson<JsonElement>().TryGetProperty("message", out var message) && message.GetString() is { Length: > 0 } text)
                Toast.MakeText(this, text, ToastLength.Short)!.Show();
        }
        catch (LinkException ex)
        {
            Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show();
        }
        await LoadAsync();
    }

    private int Dp(int value) => (int)(value * Resources!.DisplayMetrics!.Density);
}
