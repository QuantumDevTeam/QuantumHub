// #<UNRV>
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace QuantumHub.VrChatPanel;

/// <summary>Скругление углов: окну без заголовка Windows 11 сама его не делает.</summary>
internal static partial class WindowCorners
{
    private const int CornerPreference = 33;
    private const int RoundCorners = 2;

    /// <summary>Скругляет углы. На Windows 10 ничего не меняет.</summary>
    /// <param name="window">Окно, у которого уже есть дескриптор.</param>
    public static void Round(Window window)
    {
        var value = RoundCorners;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, CornerPreference, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
