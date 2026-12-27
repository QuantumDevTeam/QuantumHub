using Android.Content;
using Android.OS;
using QuantumHub.Mobile.Protocol;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Функция телефона: набор методов, которые может звать хаб. Решает, что и когда делать, плагин на ПК, а телефон только
/// исполняет. Новая функция — новый класс здесь и строка в <see cref="Features.Create"/>.
/// </summary>
internal interface IPhoneFeature
{
    /// <summary>Имя в списке возможностей, который видят плагины.</summary>
    string Name { get; }

    /// <summary>Объявляет методы на новом соединении.</summary>
    void Attach(LinkConnection link);

    /// <summary>Соединение закрылось: остановить всё, что работало на него.</summary>
    void Detach();
}

internal static class Features
{
    public static readonly string[] All = ["device.info", ScreenFeature.FeatureName, CameraFeature.FeatureName, NoticeFeature.FeatureName];

    public static IPhoneFeature[] Create(LinkService service) => [new DeviceInfoFeature(service), new ScreenFeature(service), new CameraFeature(service), new NoticeFeature(service)];
}

/// <summary>device.info: батарея и прочее о телефоне. Ещё и простая проверка, что связь работает.</summary>
internal sealed class DeviceInfoFeature(Context context) : IPhoneFeature
{
    public string Name => "device.info";

    public void Attach(LinkConnection link) => link.Handle("device.info", (_, _) =>
    {
        var battery = SystemServices.Get<BatteryManager>(context, Context.BatteryService);
        var device = AppStore.Device(context);
        return ValueTask.FromResult(LinkPayload.Json(new
        {
            name = device.Name,
            model = device.Model,
            os = device.Os,
            sdk = (int)Build.VERSION.SdkInt,
            battery = battery?.GetIntProperty((int)BatteryProperty.Capacity),
            charging = battery?.IsCharging,
        }));
    });

    public void Detach() { }
}
