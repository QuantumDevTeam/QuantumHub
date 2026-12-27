using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Orientation = Android.Widget.Orientation;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using QuantumHub.Mobile.Protocol;
using OperationCanceledException = System.OperationCanceledException;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Единственный экран: найти ПК, сопрячь, посмотреть состояние. Вся работа идёт в <see cref="LinkService"/>, экран
/// можно закрыть.
/// </summary>
[Activity(Label = "@string/app_name", MainLauncher = true, Exported = true, Theme = "@android:style/Theme.DeviceDefault.DayNight",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : Activity
{
    private static readonly Color Accent = Color.Rgb(0x5B, 0x5B, 0xF6);
    private static readonly Color Good = Color.Rgb(0x2E, 0xA0, 0x5B);
    private static readonly Color Bad = Color.Rgb(0xD9, 0x4A, 0x4A);

    private TextView _hubName = null!;
    private TextView _status = null!;
    private View _dot = null!;
    private LinearLayout _found = null!;
    private EditText _address = null!;
    private Button _search = null!;
    private View _connected = null!;
    private View _battery = null!;
    private Button _showScreen = null!;
    private Button _showCamera = null!;
    private LinearLayout _panels = null!;
    private View _panelsCard = null!;
    private View _noticesCard = null!;
    private bool _panelsLoaded;
    private View _pairPanel = null!;
    private View _codePanel = null!;
    private TextView _code = null!;
    private TextView _codeHint = null!;
    private Button _codeOk = null!;
    private CancellationTokenSource? _pairing;
    private TaskCompletionSource<bool>? _phoneConfirm;

    /// <summary>На экране ли приложение: только тогда можно сразу открыть системный запрос.</summary>
    public static bool IsVisible { get; private set; }

    private bool Dark => (Resources!.Configuration!.UiMode & UiMode.NightMask) == UiMode.NightYes;
    private Color Surface => Dark ? Color.Rgb(0x26, 0x26, 0x2C) : Color.Rgb(0xF1, 0xF1, 0xF6);
    private Color Muted => Dark ? Color.Rgb(0xA0, 0xA0, 0xAA) : Color.Rgb(0x6A, 0x6A, 0x75);

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        LinkService.CreateChannels(this);
        SetContentView(BuildLayout());

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu &&
            CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions([Android.Manifest.Permission.PostNotifications], 1);

        if (AppStore.Hub(this) is not null) LinkService.Start(this);
    }

    protected override void OnResume()
    {
        base.OnResume();
        IsVisible = true;
        LinkService.StatusChanged += OnStatus;
        LinkService.HubEvent += OnHubEvent;
        _panelsLoaded = false;
        Refresh();
        // Открыли приложение, значит связь нужна сейчас: ждать паузу незачем.
        if (LinkService.Current is { } service) service.Check();
        else if (AppStore.Hub(this) is not null) LinkService.Start(this);
    }

    protected override void OnPause()
    {
        IsVisible = false;
        LinkService.StatusChanged -= OnStatus;
        LinkService.HubEvent -= OnHubEvent;
        base.OnPause();
    }

    private void OnStatus() => RunOnUiThread(Refresh);

    private void OnHubEvent(string topic, LinkPayload payload)
    {
        if (topic != "panels.changed") return;
        RunOnUiThread(() =>
        {
            _panelsLoaded = false;
            Refresh();
        });
    }

    /// <summary>Пульты плагинов с ПК. Какие есть, решает ПК: поставил плагин с пультом — он появился здесь.</summary>
    private async Task LoadPanelsAsync()
    {
        _panelsLoaded = true;
        try
        {
            var service = LinkService.Current;
            if (service is null) return;
            var reply = await Task.Run(() => service.CallHubAsync("panels.list"));
            var panels = reply.AsJson<List<System.Text.Json.JsonElement>>() ?? [];
            _panels.RemoveAllViews();
            foreach (var panel in panels)
            {
                var owner = panel.GetProperty("owner").GetString() ?? string.Empty;
                var id = panel.GetProperty("id").GetString() ?? string.Empty;
                var title = panel.GetProperty("title").GetString() ?? id;
                var button = Flat(title + "   ›", Accent);
                button.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
                if (panel.TryGetProperty("icon", out var icon) && icon.GetString() is { Length: > 0 } name) _ = SetPanelIconAsync(button, owner, id, name);
                button.Click += (_, _) => StartActivity(new Intent(this, typeof(PanelActivity))
                    .PutExtra(PanelActivity.OwnerExtra, owner).PutExtra(PanelActivity.IdExtra, id).PutExtra(PanelActivity.TitleExtra, title));
                _panels.AddView(button);
            }
            _panelsCard.Visibility = panels.Count > 0 ? ViewStates.Visible : ViewStates.Gone;
        }
        catch (LinkException)
        {
            _panelsLoaded = false;
        }
    }

    // #<UNRV>
    private async Task SetPanelIconAsync(Button button, string owner, string id, string name)
    {
        if (await PanelImages.LoadAsync(owner, id, name) is not { } bitmap) return;
        var icon = new BitmapDrawable(Resources, bitmap);
        icon.SetBounds(0, 0, Dp(28), Dp(28));
        button.SetCompoundDrawables(icon, null, null, null);
        button.CompoundDrawablePadding = Dp(12);
    }

    // #<UNRV>
    /// <summary>Что показывать в шторке. Звук и вид каждого вида уведомлений настраиваются в самой системе.</summary>
    private View NoticesCard()
    {
        var card = Card();
        card.AddView(Label(Text.T("В шторке", "In the notification shade"), 18, null));
        var player = new Switch(this) { Text = Text.T("Плеер ПК", "PC player"), TextSize = 16, Checked = AppStore.ShowPlayer(this) };
        var notices = new Switch(this) { Text = Text.T("Уведомления с ПК", "Notifications from the PC"), TextSize = 16, Checked = AppStore.ShowNotices(this) };
        foreach (var toggle in new[] { player, notices })
        {
            toggle.SetMinHeight(Dp(48));
            toggle.CheckedChange += (_, _) =>
            {
                AppStore.SaveNotices(this, player.Checked, notices.Checked);
                LinkService.Current?.ApplyNoticeSettings();
            };
            card.AddView(toggle);
        }

        var events = Flat(Text.T("Последние события   ›", "Recent events   ›"), Muted);
        events.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
        events.Click += (_, _) => StartActivity(new Intent(this, typeof(FeedActivity)));
        card.AddView(events);
        return card;
    }

    private void Refresh()
    {
        var hub = AppStore.Hub(this);
        var pairing = _codePanel.Visibility == ViewStates.Visible;
        _noticesCard.Visibility = _connected.Visibility = hub is null ? ViewStates.Gone : ViewStates.Visible;
        _pairPanel.Visibility = hub is null && !pairing ? ViewStates.Visible : ViewStates.Gone;
        _battery.Visibility = hub is not null && !IgnoresBatteryOptimizations ? ViewStates.Visible : ViewStates.Gone;
        if (hub is null) return;

        _hubName.Text = hub.HubName;
        _status.Text = $"{(LinkService.Status.Length > 0 ? LinkService.Status : Text.T("Запускаю…", "Starting…"))}\n{hub.Host}:{hub.Port}";
        Tint(_dot, LinkService.Connected ? Good : Muted);
        _showScreen.Enabled = _showCamera.Enabled = LinkService.Connected;
        if (!LinkService.Connected)
        {
            _panelsCard.Visibility = ViewStates.Gone;
            _panelsLoaded = false;
        }
        else if (!_panelsLoaded)
        {
            _ = LoadPanelsAsync();
        }
        _showScreen.Alpha = _showCamera.Alpha = LinkService.Connected ? 1f : 0.5f;
    }

    private View BuildLayout()
    {
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(Dp(20), Dp(48), Dp(20), Dp(24));

        root.AddView(new TextView(this) { Text = "QuantumHub", TextSize = 30, Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal) });
        var subtitle = Label(Text.T("Телефон для твоего ПК", "Your phone, for your PC"), 15, Muted);
        subtitle.SetPadding(0, Dp(2), 0, Dp(20));
        root.AddView(subtitle);

        // Подключено.
        var connected = Card();
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        _dot = new View(this);
        _dot.Background = Round(Muted, Dp(6));
        row.AddView(_dot, new LinearLayout.LayoutParams(Dp(12), Dp(12)) { RightMargin = Dp(12) });
        _hubName = Label(string.Empty, 20, null);
        row.AddView(_hubName);
        connected.AddView(row);
        _status = Label(string.Empty, 14, Muted);
        _status.SetPadding(0, Dp(8), 0, Dp(16));
        connected.AddView(_status);
        // Главное: одна кнопка — и на ПК открывается окно.
        _showScreen = Primary(Text.T("Показать экран на ПК", "Show the screen on the PC"));
        _showScreen.Click += (_, _) => Ask("screen", null);
        connected.AddView(_showScreen, Spaced());
        _showCamera = Primary(Text.T("Камера на ПК", "Camera on the PC"));
        _showCamera.Background = Round(Dark ? Color.Rgb(0x3A, 0x3A, 0x48) : Color.Rgb(0xDD, 0xDD, 0xEE), Dp(24));
        _showCamera.SetTextColor(Dark ? Color.White : Color.Rgb(0x20, 0x20, 0x30));
        _showCamera.Click += (_, _) => Ask("camera", new { camera = "back" });
        connected.AddView(_showCamera, Spaced());

        // #<UNRV>
        var reconnect = Flat(Text.T("Переподключиться", "Reconnect"), Accent);
        reconnect.Click += (_, _) => LinkService.Reconnect(this);
        connected.AddView(reconnect);

        var forget = Flat(Text.T("Отключиться и забыть ПК", "Disconnect and forget the PC"), Bad);
        forget.Click += (_, _) =>
        {
            LinkService.Stop(this);
            AppStore.SaveHub(this, null);
            Refresh();
        };
        connected.AddView(forget);
        _connected = connected;
        root.AddView(connected, Spaced());

        // Прошивки вроде HiOS и MIUI замораживают приложение даже со службой на переднем плане.
        var battery = Card();
        battery.AddView(Label(Text.T("Не усыплять связь", "Keep the link awake"), 16, null));
        var batteryHint = Label(Text.T("Иначе система заморозит приложение через несколько секунд после выключения экрана, и ПК потеряет телефон.",
            "Otherwise the system freezes the app a few seconds after the screen goes off, and the PC loses the phone."), 14, Muted);
        batteryHint.SetPadding(0, Dp(6), 0, Dp(12));
        battery.AddView(batteryHint);
        var allow = Primary(Text.T("Разрешить работу в фоне", "Allow background work"));
        allow.Click += (_, _) =>
        {
            var intent = new Intent(Android.Provider.Settings.ActionRequestIgnoreBatteryOptimizations)
                .SetData(Android.Net.Uri.Parse("package:" + PackageName));
            try { StartActivity(intent); }
            catch (ActivityNotFoundException) { StartActivity(new Intent(Android.Provider.Settings.ActionIgnoreBatteryOptimizationSettings)); }
        };
        battery.AddView(allow);
        _battery = battery;
        root.AddView(battery, Spaced());

        // Пульты: компаньоны плагинов ПК, которые живут на телефоне.
        var panelsCard = Card();
        panelsCard.AddView(Label(Text.T("Пульты", "Remotes"), 18, null));
        _panels = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _panels.SetPadding(0, Dp(6), 0, 0);
        panelsCard.AddView(_panels);
        panelsCard.Visibility = ViewStates.Gone;
        _panelsCard = panelsCard;
        root.AddView(panelsCard, Spaced());

        _noticesCard = NoticesCard();
        root.AddView(_noticesCard, Spaced());

        // Поиск и сопряжение.
        var pair = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var searchCard = Card();
        searchCard.AddView(Label(Text.T("Подключить к компьютеру", "Connect to a PC"), 18, null));
        var hint = Label(Text.T("Телефон и ПК должны быть в одной сети, а на ПК работать QuantumHub с плагином Mobile.",
            "The phone and the PC must be on the same network, with QuantumHub and the Mobile plugin running on the PC."), 14, Muted);
        hint.SetPadding(0, Dp(6), 0, Dp(14));
        searchCard.AddView(hint);
        _search = Primary(Text.T("Найти компьютер", "Find the PC"));
        _search.Click += async (_, _) => await SearchAsync();
        searchCard.AddView(_search);
        _found = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _found.SetPadding(0, Dp(8), 0, 0);
        searchCard.AddView(_found);
        pair.AddView(searchCard, Spaced());

        var manualCard = Card();
        manualCard.AddView(Label(Text.T("По адресу", "By address"), 16, null));
        var manual = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        manual.SetGravity(GravityFlags.CenterVertical);
        _address = new EditText(this)
        {
            Hint = "192.168.1.10",
            InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationUri,
        };
        _address.SetSingleLine(true);
        manual.AddView(_address, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        var connect = Flat(Text.T("Подключить", "Connect"), Accent);
        connect.Click += (_, _) =>
        {
            var (host, port) = ParseAddress(_address.Text ?? string.Empty);
            if (host.Length > 0) _ = PairAsync(host, port, host);
        };
        manual.AddView(connect);
        manualCard.AddView(manual);
        pair.AddView(manualCard, Spaced());
        _pairPanel = pair;
        root.AddView(pair);

        // Код сверки: выбор на обеих сторонах, как при сопряжении Bluetooth.
        var codeCard = Card();
        codeCard.SetGravity(GravityFlags.CenterHorizontal);
        codeCard.AddView(Label(Text.T("Код сопряжения", "Pairing code"), 16, Muted));
        _code = new TextView(this) { TextSize = 44, Gravity = GravityFlags.Center, LetterSpacing = 0.08f };
        _code.SetTypeface(Typeface.Monospace, TypefaceStyle.Bold);
        _code.SetPadding(0, Dp(12), 0, Dp(8));
        codeCard.AddView(_code);
        _codeHint = Label(Text.T("Совпадает с кодом на экране ПК?", "Does it match the code on the PC?"), 15, Muted);
        _codeHint.Gravity = GravityFlags.Center;
        _codeHint.SetPadding(0, 0, 0, Dp(16));
        codeCard.AddView(_codeHint);
        var buttons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var cancel = Flat(Text.T("Отмена", "Cancel"), Muted);
        cancel.Click += (_, _) =>
        {
            _phoneConfirm?.TrySetResult(false);
            _pairing?.Cancel();
        };
        buttons.AddView(cancel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1) { RightMargin = Dp(8) });
        _codeOk = Primary(Text.T("Совпадает", "It matches"));
        _codeOk.Click += (_, _) =>
        {
            _phoneConfirm?.TrySetResult(true);
            _codeOk.Enabled = false;
            _codeHint.Text = Text.T("Теперь подтверди на ПК", "Now confirm on the PC");
        };
        buttons.AddView(_codeOk, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        codeCard.AddView(buttons, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        codeCard.Visibility = ViewStates.Gone;
        _codePanel = codeCard;
        root.AddView(codeCard, Spaced());

        var footer = Label(Text.T("Что делать с телефоном, решают плагины на ПК: например, Mobile Screen показывает его экран в окне.",
            "Plugins on the PC decide what to do with the phone: Mobile Screen, for example, shows its screen in a window."), 13, Muted);
        footer.SetPadding(Dp(4), Dp(8), Dp(4), 0);
        root.AddView(footer);

        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.AddView(root);
        return scroll;
    }

    private async Task SearchAsync()
    {
        _search.Enabled = false;
        _found.RemoveAllViews();
        _found.AddView(Label(Text.T("Ищу…", "Searching…"), 14, Muted));
        try
        {
            var hubs = await Task.Run(() => LinkDiscovery.FindAsync(TimeSpan.FromSeconds(2), CancellationToken.None));
            _found.RemoveAllViews();
            if (hubs.Count == 0)
            {
                _found.AddView(Label(Text.T("Не нашёл. Проверь, что ПК в той же сети, а брандмауэр Windows пропускает QuantumHub. Можно ввести адрес ниже.",
                    "Nothing found. Check that the PC is on the same network and Windows Firewall allows QuantumHub. You can type the address below."), 14, Bad));
            }
            foreach (var hub in hubs)
            {
                var button = Flat($"{hub.Name}   ·   {hub.Host}", Accent);
                button.Click += (_, _) => _ = PairAsync(hub.Host, hub.Port, hub.Name);
                _found.AddView(button);
            }
        }
        catch (Exception ex)
        {
            _found.RemoveAllViews();
            _found.AddView(Label(ex.Message, 14, Bad));
        }
        finally
        {
            _search.Enabled = true;
        }
    }

    private async Task PairAsync(string host, int port, string name)
    {
        _pairing?.Cancel();
        var cts = _pairing = new CancellationTokenSource();
        var confirm = _phoneConfirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _found.RemoveAllViews();
        _found.AddView(Label(Text.T($"Подключаюсь к {name}…", $"Connecting to {name}…"), 14, Muted));
        try
        {
            var deviceId = AppStore.DeviceId(this);
            var device = AppStore.Device(this);
            var hub = await Task.Run(() => PhoneLink.PairAsync(host, port, deviceId, device, code => RunOnUiThread(() =>
            {
                _code.Text = code;
                _codeHint.Text = Text.T("Совпадает с кодом на экране ПК?", "Does it match the code on the PC?");
                _codeOk.Enabled = true;
                _codePanel.Visibility = ViewStates.Visible;
                _pairPanel.Visibility = ViewStates.Gone;
            }), cts.Token));

            // ПК уже подтвердил. Сохраняем, только если и здесь сказали «совпадает».
            if (!await confirm.Task) throw new OperationCanceledException();
            AppStore.SaveHub(this, hub);
            LinkService.Start(this);
            ShowResult(null);
        }
        catch (LinkException ex) when (ex.Status == Protocol.Proto.LinkStatus.LinkDenied)
        {
            ShowResult(Text.T("ПК отклонил сопряжение.", "The PC declined pairing."));
        }
        catch (OperationCanceledException)
        {
            ShowResult(Text.T("Сопряжение отменено.", "Pairing cancelled."));
        }
        catch (Exception ex)
        {
            ShowResult(Text.T($"Не вышло: {ex.Message}", $"Failed: {ex.Message}"));
        }
    }

    private void ShowResult(string? error)
    {
        _codePanel.Visibility = ViewStates.Gone;
        _found.RemoveAllViews();
        if (error is not null) _found.AddView(Label(error, 14, Bad));
        Refresh();
    }

    private void Ask(string feature, object? options)
    {
        if (LinkService.Current?.RequestOnPc(feature, options) != true)
            Toast.MakeText(this, Text.T("Нет связи с ПК", "No link to the PC"), ToastLength.Short)!.Show();
    }

    private bool IgnoresBatteryOptimizations =>
        SystemServices.Get<PowerManager>(this, PowerService).IsIgnoringBatteryOptimizations(PackageName);

    private static (string Host, int Port) ParseAddress(string text)
    {
        text = text.Trim();
        var colon = text.LastIndexOf(':');
        if (colon > 0 && int.TryParse(text[(colon + 1)..], out var port) && port is > 0 and < 65536) return (text[..colon], port);
        return (text, LinkDiscovery.DefaultPort);
    }

    private LinearLayout Card()
    {
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        card.SetPadding(Dp(18), Dp(16), Dp(18), Dp(16));
        card.Background = Round(Surface, Dp(20));
        return card;
    }

    private LinearLayout.LayoutParams Spaced() =>
        new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(14) };

    private TextView Label(string text, float size, Color? color)
    {
        var label = new TextView(this) { Text = text, TextSize = size };
        if (color is { } c) label.SetTextColor(c);
        return label;
    }

    private Button Primary(string text)
    {
        var button = new Button(this) { Text = text, TextSize = 15, StateListAnimator = null };
        button.SetAllCaps(false);
        button.SetTextColor(Color.White);
        button.Background = Round(Accent, Dp(24));
        button.SetMinHeight(Dp(48));
        return button;
    }

    private Button Flat(string text, Color color)
    {
        var button = new Button(this) { Text = text, TextSize = 15, StateListAnimator = null };
        button.SetAllCaps(false);
        button.SetTextColor(color);
        button.Background = Round(Color.Transparent, Dp(24));
        return button;
    }

    private static GradientDrawable Round(Color color, int radius)
    {
        var shape = new GradientDrawable();
        shape.SetColor(color);
        shape.SetCornerRadius(radius);
        return shape;
    }

    private static void Tint(View view, Color color) => ((GradientDrawable)view.Background!).SetColor(color);

    private int Dp(int value) => (int)(value * Resources!.DisplayMetrics!.Density);
}
