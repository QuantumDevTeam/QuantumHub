// #<UNRV>
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Settings = Android.Provider.Settings;

namespace QuantumHub.Mobile.App;

/// <summary>Всё, что приложению нужно от системы.</summary>
internal static class SetupSteps
{
    /// <summary>Номер запроса разрешения.</summary>
    public const int RequestCode = 1;

    /// <summary>Разрешения этого телефона: лишние для его версии и прошивки не показываются.</summary>
    /// <param name="context">Контекст приложения.</param>
    public static List<SetupStep> For(Context context)
    {
        var steps = new List<SetupStep>();
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            steps.Add(Permission(context, Android.Manifest.Permission.PostNotifications, true, Text.T("Уведомления", "Notifications"),
                Text.T("Плеер ПК, уведомления с ПК и просьбы вроде «покажи экран».", "The PC player, notifications from the PC and requests such as showing the screen.")));

        steps.Add(new SetupStep(Text.T("Работа в фоне", "Background work"),
            Text.T("Иначе система усыпит приложение вскоре после выключения экрана.", "Otherwise the system puts the app to sleep soon after the screen goes off."),
            true, () => IgnoresBattery(context), AskBattery));

        if (FirmwareScreens.AutoStart(context) is { } autoStart)
            steps.Add(new SetupStep(Text.T("Автозапуск", "Auto-start"),
                Text.T("Прошивка замораживает приложения сама. Включи QuantumHub в списке, а в недавних приложениях поставь на него замок.",
                    "This phone freezes apps on its own. Turn QuantumHub on in the list and lock it in the recent apps."),
                true, () => AppStore.AutoStartOpened(context), activity =>
                {
                    AppStore.SetAutoStartOpened(activity, true);
                    Open(activity, autoStart);
                }));

        steps.Add(Permission(context, Android.Manifest.Permission.Camera, false, Text.T("Камера", "Camera"),
            Text.T("Чтобы показывать камеру телефона на ПК.", "To show the phone camera on the PC.")));
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
            steps.Add(Permission(context, Android.Manifest.Permission.RecordAudio, false, Text.T("Звук телефона", "Phone sound"),
                Text.T("Чтобы вместе с экраном на ПК шёл звук. Android называет это доступом к микрофону, но сам микрофон не пишется.",
                    "To send sound along with the screen. Android calls it microphone access, but the microphone itself is not recorded.")));
        return steps;
    }

    /// <summary>Не хватает ли чего-то, без чего связь или уведомления не работают.</summary>
    /// <param name="context">Контекст приложения.</param>
    public static bool Missing(Context context) => For(context).Any(step => step.Required && !step.IsDone());

    /// <summary>Открывает страницу приложения в настройках: после второго отказа Android запрос больше не показывает.</summary>
    /// <param name="activity">Экран приложения.</param>
    public static void OpenAppSettings(Activity activity) =>
        activity.StartActivity(new Intent(Settings.ActionApplicationDetailsSettings).SetData(Android.Net.Uri.Parse("package:" + activity.PackageName)));

    private static SetupStep Permission(Context context, string permission, bool required, string title, string hint) =>
        new(title, hint, required, () => context.CheckSelfPermission(permission) == Android.Content.PM.Permission.Granted,
            activity => activity.RequestPermissions([permission], RequestCode));

    private static bool IgnoresBattery(Context context) =>
        SystemServices.Get<PowerManager>(context, Context.PowerService).IsIgnoringBatteryOptimizations(context.PackageName);

    private static void AskBattery(Activity activity)
    {
        var intent = new Intent(Settings.ActionRequestIgnoreBatteryOptimizations).SetData(Android.Net.Uri.Parse("package:" + activity.PackageName));
        try { activity.StartActivity(intent); }
        catch (ActivityNotFoundException) { activity.StartActivity(new Intent(Settings.ActionIgnoreBatteryOptimizationSettings)); }
    }

    private static void Open(Activity activity, Intent intent)
    {
        try { activity.StartActivity(intent); }
        // Прошивка может закрыть свой экран от чужих приложений.
        catch (Exception ex) when (ex is ActivityNotFoundException or Java.Lang.SecurityException) { OpenAppSettings(activity); }
    }
}
