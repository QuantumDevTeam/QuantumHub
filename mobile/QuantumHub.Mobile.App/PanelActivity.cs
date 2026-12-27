using System.Text.Json;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using QuantumHub.Mobile.Protocol;
using Orientation = Android.Widget.Orientation;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Пульт плагина с ПК: плитки как на панели SteamVR. Что на плитках и что делает нажатие, решает плагин; телефон только
/// рисует и пересылает нажатия. Пульт перерисовывается, когда плагин сообщает, что он поменялся.
/// </summary>
[Activity(Exported = false, Theme = "@android:style/Theme.DeviceDefault.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize, WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class PanelActivity : Activity, ITileHost
{
    public const string OwnerExtra = "owner";
    public const string IdExtra = "id";
    public const string TitleExtra = "title";

    private string _owner = string.Empty;
    private string _id = string.Empty;
    private LinearLayout _tiles = null!;
    private TextView _title = null!;
    private TextView _error = null!;
    private readonly Handler _refresh = new(Looper.MainLooper!);
    private readonly List<TileView> _views = [];
    private string _layout = string.Empty;
    // Нажатия уходят по одному: иначе старое значение ползунка могло бы обогнать новое.
    private readonly SemaphoreSlim _pressing = new(1, 1);
    private bool _loading;
    private bool _again;

    /// <inheritdoc/>
    public Context Context => this;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _owner = Intent?.GetStringExtra(OwnerExtra) ?? string.Empty;
        _id = Intent?.GetStringExtra(IdExtra) ?? string.Empty;
        Window?.SetStatusBarColor(Look.Back);
        Window?.SetNavigationBarColor(Look.Back);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(Dp(16), Dp(40), Dp(16), Dp(16));
        root.SetBackgroundColor(Look.Back);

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
        _error.SetTextColor(Look.Danger);
        _error.SetPadding(0, Dp(12), 0, 0);
        root.AddView(_error);

        _tiles = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _tiles.SetPadding(0, Dp(16), 0, 0);
        root.AddView(_tiles);

        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.SetBackgroundColor(Look.Back);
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
        _refresh.RemoveCallbacksAndMessages(null);
        foreach (var view in _views) view.Stop();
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

    // #<UNRV>
    /// <summary>Загружает пульт. Если во время загрузки что-то ещё поменялось, повторяет её один раз, сколько бы событий ни пришло.</summary>
    private async Task LoadAsync()
    {
        _again = true;
        if (_loading) return;
        _loading = true;
        try
        {
            while (_again)
            {
                _again = false;
                await LoadOnceAsync();
            }
        }
        finally
        {
            _loading = false;
        }
    }

    // #<UNRV>
    private async Task LoadOnceAsync()
    {
        _refresh.RemoveCallbacksAndMessages(null);
        try
        {
            var reply = await CallAsync("panel.get", new { owner = _owner, id = _id });
            if (reply.AsJson<PanelModel>() is not { } panel) return;
            _error.Visibility = ViewStates.Gone;
            if (panel.Title.Length > 0) _title.Text = panel.Title;
            Render(panel.Tiles);
            if (panel.RefreshSeconds > 0 && HasWindowFocus) _refresh.PostDelayed(() => _ = LoadAsync(), (long)(Math.Max(1, panel.RefreshSeconds) * 1000));
        }
        catch (LinkException ex)
        {
            _error.Text = ex.Message;
            _error.Visibility = ViewStates.Visible;
        }
    }

    // #<UNRV>
    /// <summary>Вернулись из списка выбора или шторки: обновление по времени пора продолжить.</summary>
    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus && !IsFinishing) _ = LoadAsync();
    }

    private static Task<LinkPayload> CallAsync(string method, object body)
    {
        var service = LinkService.Current ?? throw new LinkException(Protocol.Proto.LinkStatus.LinkError, Text.T("Нет связи с ПК", "No link to the PC"));
        return Task.Run(() => service.CallHubAsync(method, body));
    }

    // #<UNRV>
    /// <summary>Плитки пересоздаются, только если поменялся их набор. Иначе каждая обновляется на своём месте.</summary>
    private void Render(List<PanelTile> tiles)
    {
        var layout = string.Join('\n', tiles.Select(tile => $"{tile.Id}|{tile.Kind}|{tile.Size}"));
        if (layout != _layout)
        {
            _layout = layout;
            Build(tiles);
        }

        for (var i = 0; i < tiles.Count; i++) _views[i].Update(tiles[i]);
    }

    // #<UNRV>
    /// <summary>Половинные плитки встают парами, целые — по одной в строку.</summary>
    private void Build(List<PanelTile> tiles)
    {
        foreach (var view in _views) view.Stop();
        _views.Clear();
        _tiles.RemoveAllViews();
        LinearLayout? row = null;
        foreach (var tile in tiles)
        {
            var full = tile.Size == "full";
            if (full || row is null || row.ChildCount >= 2)
            {
                row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                _tiles.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(10) });
            }

            var view = TileView.Create(this, tile.Kind);
            _views.Add(view);
            row.AddView(view.Box, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1)
            {
                RightMargin = full || row.ChildCount == 1 ? 0 : Dp(5),
                LeftMargin = full || row.ChildCount == 0 ? 0 : Dp(5),
            });
            if (full) row = null;
        }

        // Одинокая половинка в конце не должна растягиваться на всю ширину. Высота у пустой пары та же, что у плитки: с любой другой
        // ряд мерил бы себя по ней, и плитка сжалась бы в полоску.
        if (row is { ChildCount: 1 }) row.AddView(new View(this), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1) { LeftMargin = Dp(5) });
    }

    // #<UNRV>
    /// <inheritdoc/>
    public void Press(string tile, string? value = null) => _ = PressAsync(tile, value);

    // #<UNRV>
    /// <inheritdoc/>
    public void LoadImage(ImageView view, string? name)
    {
        // Имя остаётся на элементе: пока картинка шла, плитка могла получить уже другую.
        if (view.Tag?.ToString() == name) return;
        view.Tag = name;
        if (string.IsNullOrEmpty(name))
        {
            view.SetImageBitmap(null);
            view.Visibility = ViewStates.Gone;
            return;
        }

        _ = SetImageAsync(view, name);
    }

    // #<UNRV>
    private async Task SetImageAsync(ImageView view, string name)
    {
        var bitmap = await PanelImages.LoadAsync(_owner, _id, name);
        if (view.Tag?.ToString() != name) return;
        // Не вышло: в следующий раз надо попробовать снова.
        if (bitmap is null) view.Tag = null;
        view.SetImageBitmap(bitmap);
        view.Visibility = bitmap is null ? ViewStates.Gone : ViewStates.Visible;
    }

    // #<UNRV>
    private async Task PressAsync(string tile, string? value)
    {
        await _pressing.WaitAsync();
        try
        {
            var reply = await CallAsync("panel.press", new { owner = _owner, id = _id, tile, value });
            if (!reply.IsEmpty && reply.AsJson<JsonElement>().TryGetProperty("message", out var message) && message.GetString() is { Length: > 0 } text)
                Toast.MakeText(this, text, ToastLength.Short)!.Show();
        }
        catch (LinkException ex)
        {
            Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show();
        }
        finally
        {
            _pressing.Release();
        }

        await LoadAsync();
    }

    private int Dp(int value) => Look.Dp(this, value);
}
