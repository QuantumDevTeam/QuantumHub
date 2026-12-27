// #<UNRV>
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Widget;

namespace QuantumHub.Mobile.App;

/// <summary>Общее для виджетов: какие стоят на рабочем столе и как поставить новый.</summary>
internal static class WidgetHost
{
    /// <summary>Номера виджетов этого вида на рабочем столе.</summary>
    /// <param name="context">Контекст приложения.</param>
    /// <param name="type">Класс виджета.</param>
    public static int[] Ids(Context context, Type type) => AppWidgetManager.GetInstance(context)?.GetAppWidgetIds(Name(context, type)) ?? [];

    /// <summary>Просит систему поставить виджет. Окно с вопросом показывает она сама.</summary>
    /// <param name="activity">Экран приложения.</param>
    /// <param name="type">Класс виджета.</param>
    public static void Pin(Activity activity, Type type)
    {
        var manager = AppWidgetManager.GetInstance(activity)!;
        if (manager.IsRequestPinAppWidgetSupported && manager.RequestPinAppWidget(Name(activity, type), null, null)) return;
        Toast.MakeText(activity, Text.T("Поставь виджет QuantumHub с рабочего стола", "Add the QuantumHub widget from the home screen"), ToastLength.Long)!.Show();
    }

    private static ComponentName Name(Context context, Type type) => new(context, Java.Lang.Class.FromType(type));
}
