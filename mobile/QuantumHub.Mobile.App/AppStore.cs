using System.Text.Json;
using Android.Content;
using Android.OS;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;

namespace QuantumHub.Mobile.App;

/// <summary>Всё, что телефон помнит между запусками: свой id и сопряжённый хаб.</summary>
internal static class AppStore
{
    private const string File = "quantumhub";

    private static ISharedPreferences Prefs(Context context) => context.GetSharedPreferences(File, FileCreationMode.Private)!;

    /// <summary>Id телефона. Создаётся при первом запуске и больше не меняется.</summary>
    public static string DeviceId(Context context)
    {
        var prefs = Prefs(context);
        var id = prefs.GetString("deviceId", null);
        if (!string.IsNullOrEmpty(id)) return id;
        id = Guid.NewGuid().ToString("N");
        prefs.Edit()!.PutString("deviceId", id)!.Commit();
        return id;
    }

    /// <summary>Сопряжённый хаб или <see langword="null"/>.</summary>
    public static PairedHub? Hub(Context context)
    {
        var json = Prefs(context).GetString("hub", null);
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<PairedHub>(json, LinkJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Запоминает хаб или забывает его.</summary>
    public static void SaveHub(Context context, PairedHub? hub)
    {
        var edit = Prefs(context).Edit()!;
        if (hub is null) edit.Remove("hub");
        else edit.PutString("hub", JsonSerializer.Serialize(hub, LinkJson.Options));
        edit.Commit();
    }

    // #<UNRV>
    /// <summary>Показывать ли плеер ПК в шторке.</summary>
    public static bool ShowPlayer(Context context) => Prefs(context).GetBoolean("showPlayer", true);

    // #<UNRV>
    /// <summary>Показывать ли уведомления с ПК.</summary>
    public static bool ShowNotices(Context context) => Prefs(context).GetBoolean("showNotices", true);

    // #<UNRV>
    /// <summary>Запоминает, что показывать в шторке.</summary>
    public static void SaveNotices(Context context, bool player, bool notices) =>
        Prefs(context).Edit()!.PutBoolean("showPlayer", player)!.PutBoolean("showNotices", notices)!.Commit();

    // #<UNRV>
    /// <summary>Показывали ли уже экран разрешений.</summary>
    public static bool SetupShown(Context context) => Prefs(context).GetBoolean("setupShown", false);

    // #<UNRV>
    /// <summary>Экран разрешений показан: сам он больше не откроется.</summary>
    public static void SetSetupShown(Context context) => Prefs(context).Edit()!.PutBoolean("setupShown", true)!.Commit();

    // #<UNRV>
    /// <summary>Открывал ли пользователь автозапуск прошивки. Включён ли он, Android не говорит.</summary>
    public static bool AutoStartOpened(Context context) => Prefs(context).GetBoolean("autoStartOpened", false);

    // #<UNRV>
    /// <summary>Запоминает, открыт ли автозапуск.</summary>
    public static void SetAutoStartOpened(Context context, bool opened) =>
        Prefs(context).Edit()!.PutBoolean("autoStartOpened", opened)!.Commit();

    // #<UNRV>
    /// <summary>Когда пользователь открывал экономию заряда прошивки, в миллисекундах Unix. Ноль — не открывал или она не помогла.</summary>
    public static long PowerSavingOpenedAt(Context context) => Prefs(context).GetLong("powerSavingOpenedAt", 0);

    // #<UNRV>
    /// <summary>Запоминает, когда открыта экономия заряда.</summary>
    public static void SetPowerSavingOpenedAt(Context context, long at) =>
        Prefs(context).Edit()!.PutLong("powerSavingOpenedAt", at)!.Commit();

    // #<UNRV>
    /// <summary>Пульт, который выбран для виджета, или <see langword="null"/>.</summary>
    public static WidgetPanel? Widget(Context context, int id)
    {
        var json = Prefs(context).GetString($"widget.{id}", null);
        return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<WidgetPanel>(json, LinkJson.Options);
    }

    // #<UNRV>
    /// <summary>Запоминает пульт виджета или забывает его, если виджет убрали.</summary>
    public static void SaveWidget(Context context, int id, WidgetPanel? panel)
    {
        var edit = Prefs(context).Edit()!;
        if (panel is null) edit.Remove($"widget.{id}");
        else edit.PutString($"widget.{id}", JsonSerializer.Serialize(panel, LinkJson.Options));
        edit.Commit();
    }

    /// <summary>Что телефон сообщает о себе хабу.</summary>
    public static DeviceInfo Device(Context context)
    {
        var name = Android.Provider.Settings.Global.GetString(context.ContentResolver, "device_name");
        var info = new DeviceInfo
        {
            Name = string.IsNullOrWhiteSpace(name) ? Build.Model ?? "Android" : name,
            // У многих марок производитель уже входит в модель: «TECNO LI7», а не «LI7».
            Model = (Build.Model ?? string.Empty).StartsWith(Build.Manufacturer ?? "\0", StringComparison.OrdinalIgnoreCase)
                ? Build.Model!
                : $"{Build.Manufacturer} {Build.Model}".Trim(),
            Os = $"Android {Build.VERSION.Release}",
            AppVersion = context.PackageManager?.GetPackageInfo(context.PackageName!, 0)?.VersionName ?? "1.0.0",
        };
        info.Features.Add(Features.All);
        return info;
    }
}
