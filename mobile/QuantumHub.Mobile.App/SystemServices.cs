using Android.Content;
using Android.Runtime;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Системные службы Android. Обычное приведение C# к интерфейсу Java (IWindowManager) падает с InvalidCastException:
/// обёртка ещё не знает, кто она. JavaCast спрашивает саму Java.
/// </summary>
internal static class SystemServices
{
    public static T Get<T>(Context context, string name) where T : class, IJavaObject =>
        context.GetSystemService(name)?.JavaCast<T>() ?? throw new InvalidOperationException($"No system service {name}.");
}
