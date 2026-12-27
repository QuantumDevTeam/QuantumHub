// #<UNRV>
using System.Runtime.InteropServices;

namespace QuantumHub.Client;

/// <summary>
/// Прячет окно от записи: на экране оно видно, а в OBS, на снимках экрана и в демонстрации его нет. Windows разрешает это только
/// программе, которой принадлежит окно, поэтому чужие окна так не спрятать.
/// </summary>
public static class WindowCapture
{
    private const uint Visible = 0;
    private const uint Excluded = 0x11;

    /// <summary>Прячет окно от записи или возвращает его. Нужна Windows 10 2004 или новее.</summary>
    /// <param name="window">Дескриптор своего окна. Нулевой ничего не меняет.</param>
    /// <param name="hidden">Прятать ли.</param>
    /// <returns><see langword="true"/>, если Windows согласилась.</returns>
    public static bool Hide(nint window, bool hidden) =>
        window != 0 && OperatingSystem.IsWindows() && SetWindowDisplayAffinity(window, hidden ? Excluded : Visible);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);
}
