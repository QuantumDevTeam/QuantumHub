// #<UNRV>
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Плеер ПК на рабочем столе. Приложения с виджетом на столе прошивки тоже не замораживают, но обязательным он из-за этого не становится:
/// для этого есть <see cref="FirmwareScreens.PowerSaving"/>.
/// </summary>
[BroadcastReceiver(Exported = true, Label = "@string/widget_player")]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/widget_player")]
public sealed class PlayerWidget : AppWidgetProvider
{
    private static readonly Lock Gate = new();
    private static PhoneNotice? _notice;
    private static Bitmap? _cover;
    private static Func<string, PendingIntent?>? _button;

    /// <summary>Стоит ли виджет на рабочем столе.</summary>
    /// <param name="context">Контекст приложения.</param>
    public static bool IsPlaced(Context context) => Ids(context).Length > 0;

    /// <summary>Просит систему поставить виджет. Окно с вопросом показывает она сама.</summary>
    /// <param name="activity">Экран приложения.</param>
    public static void Pin(Activity activity)
    {
        var manager = AppWidgetManager.GetInstance(activity)!;
        if (manager.IsRequestPinAppWidgetSupported && manager.RequestPinAppWidget(Name(activity), null, null)) return;
        Toast.MakeText(activity, Text.T("Поставь виджет «Плеер ПК» с рабочего стола", "Add the PC player widget from the home screen"), ToastLength.Long)!.Show();
    }

    /// <summary>Показывает трек.</summary>
    /// <param name="context">Контекст приложения.</param>
    /// <param name="notice">Уведомление с плеером.</param>
    /// <param name="cover">Обложка.</param>
    /// <param name="button">Намерение для кнопки "previous", "play", "pause" или "next".</param>
    internal static void Show(Context context, PhoneNotice notice, Bitmap? cover, Func<string, PendingIntent?> button)
    {
        lock (Gate) (_notice, _cover, _button) = (notice, cover, button);
        Render(context);
    }

    /// <summary>Музыки или связи больше нет.</summary>
    /// <param name="context">Контекст приложения.</param>
    internal static void Clear(Context context)
    {
        lock (Gate) (_notice, _cover, _button) = (null, null, null);
        Render(context);
    }

    /// <inheritdoc/>
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        if (context is not null) Render(context);
    }

    private static void Render(Context context)
    {
        var ids = Ids(context);
        if (ids.Length == 0) return;

        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_player);
        views.SetOnClickPendingIntent(Resource.Id.widget_root, PendingIntent.GetActivity(context, 0, new Intent(context, typeof(MainActivity)), PendingIntentFlags.Immutable));
        lock (Gate)
        {
            views.SetViewVisibility(Resource.Id.widget_buttons, _notice is null ? ViewStates.Gone : ViewStates.Visible);
            if (_cover is null) views.SetImageViewResource(Resource.Id.widget_cover, Resource.Drawable.ic_notification);
            else views.SetImageViewBitmap(Resource.Id.widget_cover, _cover);
            views.SetTextViewText(Resource.Id.widget_title, _notice?.Title ?? Text.T("Плеер ПК", "PC player"));
            views.SetTextViewText(Resource.Id.widget_text, _notice is not null ? _notice.Text
                : LinkService.Connected ? Text.T("Ничего не играет", "Nothing is playing") : Text.T("Нет связи с ПК", "No link to the PC"));

            if (_notice is not null && _button is { } button)
            {
                var toggle = _notice.Media is { Playing: true } ? "pause" : "play";
                views.SetImageViewResource(Resource.Id.widget_play, Look.Glyph(toggle));
                views.SetOnClickPendingIntent(Resource.Id.widget_previous, button("previous"));
                views.SetOnClickPendingIntent(Resource.Id.widget_play, button(toggle));
                views.SetOnClickPendingIntent(Resource.Id.widget_next, button("next"));
            }
        }

        AppWidgetManager.GetInstance(context)!.UpdateAppWidget(ids, views);
    }

    private static ComponentName Name(Context context) => new(context, Java.Lang.Class.FromType(typeof(PlayerWidget)));

    private static int[] Ids(Context context) => AppWidgetManager.GetInstance(context)?.GetAppWidgetIds(Name(context)) ?? [];
}
