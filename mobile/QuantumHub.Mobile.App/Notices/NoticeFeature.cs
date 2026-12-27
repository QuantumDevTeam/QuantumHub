// #<UNRV>
using System.Text.Json;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using QuantumHub.Mobile.Protocol;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Уведомления плагинов с ПК. Что показать, решает плагин, а пользователь может выключить плеер или остальные уведомления в приложении.
/// </summary>
internal sealed class NoticeFeature(LinkService service) : IPhoneFeature
{
    public const string FeatureName = "notices";
    public const string PressAction = "com.quantumdevteam.quantumhub.NOTICE";
    public const string ClosedAction = "com.quantumdevteam.quantumhub.NOTICE_CLOSED";
    public const string MediaChannelId = "media";
    public const string NoticeChannelId = "notices";
    public const string SilentChannelId = "notices.silent";
    private const string OwnerExtra = "owner";
    private const string IdExtra = "id";
    private const string ActionExtra = "action";
    /// <summary>Своё место, чтобы не задеть уведомления самой службы.</summary>
    private const int NotificationId = 100;
    /// <summary>Система не примет уведомление с огромной картинкой.</summary>
    private const int MaxImage = 512;
    private const int MaxWidgetImage = 192;

    private readonly Lock _gate = new();
    private readonly Dictionary<NoticeKey, ShownNotice> _ongoing = [];
    private readonly Dictionary<NoticeKey, MediaPlayerNotice> _players = [];
    /// <summary>Смахнутые пользователем.</summary>
    private readonly HashSet<NoticeKey> _closed = [];
    /// <summary>Чей плеер сейчас в виджете.</summary>
    private NoticeKey? _widget;

    public string Name => FeatureName;

    private NotificationManager Manager => SystemServices.Get<NotificationManager>(service, Context.NotificationService);

    /// <summary>Каналы: пользователь может настроить каждый в системе.</summary>
    public static void CreateChannels(NotificationManager manager)
    {
        manager.CreateNotificationChannel(new NotificationChannel(MediaChannelId, Text.T("Плеер ПК", "PC player"), NotificationImportance.Low));
        manager.CreateNotificationChannel(new NotificationChannel(NoticeChannelId, Text.T("Уведомления с ПК", "Notifications from the PC"), NotificationImportance.Default));
        manager.CreateNotificationChannel(new NotificationChannel(SilentChannelId, Text.T("Тихие уведомления с ПК", "Silent notifications from the PC"), NotificationImportance.Low));
    }

    public void Attach(LinkConnection link) => link.EventReceived += (topic, payload) =>
    {
        try
        {
            if (topic == "notice.show") Show(payload.AsJson<JsonElement>());
            else if (topic == "notice.hide") Hide(ReadKey(payload.AsJson<JsonElement>()));
        }
        catch (Exception ex) when (ex is JsonException or FormatException or Java.Lang.Exception)
        {
            // Кривое уведомление одного плагина не должно рвать связь.
            Android.Util.Log.Warn("QuantumHub", ex.ToString());
        }
    };

    /// <summary>Связи нет: постоянные уведомления устарели, а их кнопки не сработают. Когда она вернётся, ПК пришлёт их снова.</summary>
    public void Detach()
    {
        lock (_gate)
        {
            foreach (var key in _ongoing.Keys.ToList()) Remove(key);
        }
    }

    /// <summary>Убирает то, что пользователь выключил в приложении, и возвращает то, что включил.</summary>
    public void ApplySettings()
    {
        lock (_gate)
        {
            foreach (var (key, shown) in _ongoing.ToList())
            {
                var notice = shown.Now;
                if (Allowed(notice)) Post(key, notice);
                else Cancel(key);
            }
        }
    }

    /// <summary>Нажатие кнопки, которое вернулось от системы.</summary>
    public void OnIntent(Intent intent)
    {
        var key = new NoticeKey(intent.GetStringExtra(OwnerExtra) ?? string.Empty, intent.GetStringExtra(IdExtra) ?? string.Empty);
        if (intent.Action == ClosedAction)
        {
            lock (_gate)
            {
                _closed.Add(key);
                ClosePlayer(key);
            }

            return;
        }

        lock (_gate)
        {
            // Кнопка обычного уведомления отвечает на вопрос, и больше оно не нужно. Постоянное уберёт сам плагин.
            if (!_ongoing.ContainsKey(key)) Cancel(key);
        }

        Press(key, intent.GetStringExtra(ActionExtra) ?? string.Empty);
    }

    private void Show(JsonElement body)
    {
        if (body.GetProperty("notice").Deserialize<PhoneNotice>(LinkJson.Options) is not { } notice) return;
        var key = new NoticeKey(body.GetProperty("owner").GetString() ?? string.Empty, notice.Id);
        // Постоянные (плеер, ход работы) видно и так, а лента помнит то, что исчезает.
        if (!notice.Ongoing) FeedActivity.Feed.Add(new FeedEntry(DateTimeOffset.Now, notice.Title, notice.Text, key.Tag));
        lock (_gate)
        {
            // Смахнутое постоянное не возвращается с каждым обновлением. Но музыку включили снова — значит, плеер опять нужен.
            if (!notice.Ongoing || (notice.Media is { Playing: true } && !WasPlaying(key))) _closed.Remove(key);
            if (notice.Ongoing) _ongoing[key] = new ShownNotice(notice, SystemClock.ElapsedRealtime());
            else _ongoing.Remove(key);
            if (Allowed(notice) && !_closed.Contains(key)) Post(key, notice);
            if (notice is { Media: not null, Ongoing: true }) ShowWidget(key, notice);
        }
    }

    /// <summary>Виджет поставили сами, поэтому он не зависит от того, включён ли плеер в шторке и смахнули ли его.</summary>
    private void ShowWidget(NoticeKey key, PhoneNotice notice)
    {
        _widget = key;
        PlayerWidget.Show(service, notice, Image(notice, MaxWidgetImage), action => Send(key, PressAction, action));
    }

    private static Bitmap? Image(PhoneNotice notice, int side) =>
        string.IsNullOrEmpty(notice.ImageBase64) ? null : PanelImages.Decode(Convert.FromBase64String(notice.ImageBase64), side);

    private void Hide(NoticeKey key)
    {
        lock (_gate) Remove(key);
    }

    private bool WasPlaying(NoticeKey key) => _ongoing.TryGetValue(key, out var before) && before.Notice.Media is { Playing: true };

    private bool Allowed(PhoneNotice notice) => notice.Media is null ? AppStore.ShowNotices(service) : AppStore.ShowPlayer(service);

    private void Remove(NoticeKey key)
    {
        _ongoing.Remove(key);
        _closed.Remove(key);
        Cancel(key);
        if (_widget != key) return;
        _widget = null;
        PlayerWidget.Clear(service);
    }

    private void Cancel(NoticeKey key)
    {
        Manager.Cancel(key.Tag, NotificationId);
        ClosePlayer(key);
    }

    private void ClosePlayer(NoticeKey key)
    {
        if (_players.Remove(key, out var player)) player.Dispose();
    }

    private void Post(NoticeKey key, PhoneNotice notice)
    {
        var image = Image(notice, MaxImage);
        var channel = notice.Media is not null ? MediaChannelId : notice.Silent || notice.Ongoing ? SilentChannelId : NoticeChannelId;
        var builder = new Notification.Builder(service, channel)
            .SetSmallIcon(Resource.Drawable.ic_notification)!
            .SetColor(Look.Accent)!
            // #<UNRV>
            // У каждого своя группа: без неё Android складывает всё в одну пачку, и связь с ПК закрывает собой остальные.
            .SetGroup(key.Tag)!
            .SetContentTitle(notice.Title)!
            .SetContentText(notice.Text)!
            .SetLargeIcon(image)!
            .SetOnlyAlertOnce(notice.Ongoing)!
            .SetOngoing(notice.Ongoing && notice.Media is not { Playing: false })!
            .SetAutoCancel(!notice.Ongoing)!
            .SetContentIntent(notice.Ongoing ? PendingIntent.GetActivity(service, 0, new Intent(service, typeof(MainActivity)), PendingIntentFlags.Immutable) : FeedActivity.Open(service))!
            .SetDeleteIntent(Send(key, ClosedAction, string.Empty))!;

        if (notice.Media is { } media)
        {
            Button(builder, key, "previous", Text.T("Назад", "Previous"), Resource.Drawable.ic_previous);
            Button(builder, key, media.Playing ? "pause" : "play", media.Playing ? Text.T("Пауза", "Pause") : Text.T("Играть", "Play"), media.Playing ? Resource.Drawable.ic_pause : Resource.Drawable.ic_play);
            Button(builder, key, "next", Text.T("Дальше", "Next"), Resource.Drawable.ic_next);
            if (!_players.TryGetValue(key, out var player)) _players[key] = player = new MediaPlayerNotice(service, action => Press(key, action));
            player.Apply(builder, notice, media, image);
            builder.SetVisibility(NotificationVisibility.Public);
        }
        else
        {
            foreach (var action in (notice.Actions ?? []).Take(3)) Button(builder, key, action.Id, action.Title, Resource.Drawable.ic_notification);
            if (notice.Text is { Length: > 0 }) builder.SetStyle(new Notification.BigTextStyle().BigText(notice.Text));
            if (notice.Progress is { } progress) builder.SetProgress(100, (int)Math.Clamp(progress * 100, 0, 100), false);
        }

        Manager.Notify(key.Tag, NotificationId, builder.Build());
    }

    private void Button(Notification.Builder builder, NoticeKey key, string action, string title, int icon) =>
        builder.AddAction(new Notification.Action.Builder(Icon.CreateWithResource(service, icon), title, Send(key, PressAction, action)).Build());

    /// <summary>Система вернёт нажатие службе. Данные различают кнопки: без них все получили бы одно и то же намерение.</summary>
    private PendingIntent? Send(NoticeKey key, string kind, string action)
    {
        var intent = new Intent(service, typeof(LinkService)).SetAction(kind)
            .SetData(Android.Net.Uri.Parse($"notice:{Uri.EscapeDataString(key.Tag)}/{Uri.EscapeDataString(action)}"))
            .PutExtra(OwnerExtra, key.Owner).PutExtra(IdExtra, key.Id).PutExtra(ActionExtra, action);
        // Не GetForegroundService: он заставил бы службу заново показать уведомление о связи, даже если его смахнули.
        return PendingIntent.GetService(service, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
    }

    private void Press(NoticeKey key, string action) => _ = Task.Run(async () =>
    {
        try
        {
            if (!await service.EnsureLinkAsync()) return;
            await service.CallHubAsync("notice.press", new { owner = key.Owner, id = key.Id, action });
        }
        catch (LinkException ex)
        {
            Android.Util.Log.Warn("QuantumHub", ex.Message);
        }
    });

    private static NoticeKey ReadKey(JsonElement body) => new(body.GetProperty("owner").GetString() ?? string.Empty, body.GetProperty("id").GetString() ?? string.Empty);
}
