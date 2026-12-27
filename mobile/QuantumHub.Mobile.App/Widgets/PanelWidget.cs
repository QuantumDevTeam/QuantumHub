// #<UNRV>
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.OS;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Пульт любого плагина на рабочем столе. Android не даёт добавлять виджеты с ПК, поэтому вид один на всех, а что на нём, решает плагин.
/// Таких виджетов может стоять несколько, каждый со своим пультом.
/// </summary>
[BroadcastReceiver(Exported = true, Label = "@string/widget_panel")]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/widget_panel")]
public sealed class PanelWidget : AppWidgetProvider
{
    /// <inheritdoc/>
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        if (context is not null) Refresh(context, appWidgetIds ?? []);
    }

    /// <summary>Виджет растянули: плиток помещается другое число.</summary>
    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, Bundle? newOptions)
    {
        if (context is not null) Refresh(context, [appWidgetId]);
    }

    /// <inheritdoc/>
    public override void OnDeleted(Context? context, int[]? appWidgetIds)
    {
        if (context is null) return;
        foreach (var id in appWidgetIds ?? []) AppStore.SaveWidget(context, id, null);
    }

    /// <summary>Рисует виджеты заново. Работающая служба ещё и спросит у ПК свежее.</summary>
    /// <param name="context">Контекст приложения.</param>
    /// <param name="ids">Номера виджетов.</param>
    internal static void Refresh(Context context, int[] ids)
    {
        if (LinkService.Current?.Widgets is { } widgets) widgets.Refresh(ids);
        else foreach (var id in ids) PanelWidgetView.Render(context, id, null, null);
    }
}
