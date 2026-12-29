// #<UNRV>
using System.Runtime.InteropServices;

namespace QuantumHub.MarkdownViewer;

/// <summary>Оверлей RivaTuner Statistics Server. Он загружается в чужие программы и, бывает, роняет в них WebView2.</summary>
internal static class Overlay
{
    /// <summary>Загружен ли он в нашу программу. Если да, то и в браузер тоже.</summary>
    public static bool IsHere => GetModuleHandle("RTSSHooks64.dll") != 0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string name);
}
