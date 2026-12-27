// #<UNRV>
using Android.App;
using Android.Content;

namespace QuantumHub.Mobile.App;

/// <summary>Возвращает связь после перезагрузки телефона и после обновления приложения.</summary>
[BroadcastReceiver(Exported = true)]
[IntentFilter([Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced])]
public sealed class BootReceiver : BroadcastReceiver
{
    /// <inheritdoc/>
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || AppStore.Hub(context) is null) return;
        // Из фона службу можно запустить не всегда. Не вышло — связь поднимется, когда откроют приложение.
        try { LinkService.Start(context); }
        catch (Java.Lang.IllegalStateException ex) { Android.Util.Log.Warn("QuantumHub", ex.ToString()); }
    }
}
