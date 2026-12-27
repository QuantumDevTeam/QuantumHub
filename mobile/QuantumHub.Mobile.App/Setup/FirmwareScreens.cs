// #<UNRV>
using Android.Content;
using Android.Content.PM;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Экраны автозапуска в прошивках. Обычного исключения для батареи им мало: они замораживают приложение и со службой на переднем
/// плане. Узнать, включён ли автозапуск, нельзя, можно только открыть нужный экран.
/// </summary>
internal static class FirmwareScreens
{
    /// <summary>Пакет и экран. Проверен только первый, остальные показываются, если нашлись на телефоне.</summary>
    private static readonly (string Package, string Screen)[] Known =
    [
        ("com.transsion.phonemaster", "com.cyin.himgr.autostart.AutoStartActivity"),
        ("com.miui.securitycenter", "com.miui.permcenter.autostart.AutoStartManagementActivity"),
        ("com.huawei.systemmanager", "com.huawei.systemmanager.startupmgr.ui.StartupNormalAppListActivity"),
    ];

    /// <summary>Экран автозапуска этого телефона или <see langword="null"/>.</summary>
    /// <param name="context">Контекст приложения.</param>
    public static Intent? AutoStart(Context context)
    {
        foreach (var (package, screen) in Known)
        {
            var intent = new Intent().SetComponent(new ComponentName(package, screen));
            if (context.PackageManager!.ResolveActivity(intent, PackageInfoFlags.MatchDefaultOnly) is not null) return intent;
        }

        return null;
    }
}
