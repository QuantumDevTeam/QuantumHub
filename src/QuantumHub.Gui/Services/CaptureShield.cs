// #<UNRV>
using System.Runtime.InteropServices;
using QuantumHub.Client;

namespace QuantumHub.Gui.Services;

/// <summary>
/// Прячет от записи экрана все окна программы. Одного главного мало: меню, выпадающие списки и меню трея Windows показывает отдельными окнами.
/// </summary>
public sealed class CaptureShield : IDisposable
{
    private const uint ObjectShow = 0x8002;
    private const uint RootAncestor = 2;

    private delegate bool WindowCallback(nint window, nint parameter);
    private delegate void EventCallback(nint hook, uint kind, nint window, int objectId, int childId, uint thread, uint time);

    // Windows хранит только адрес функции: без ссылки сборщик мусора её убрал бы.
    private readonly EventCallback _shown;
    private nint _hook;

    /// <summary>Создаёт выключенную защиту. Нужен поток с очередью сообщений, то есть поток окна.</summary>
    public CaptureShield() => _shown = OnShown;

    /// <summary>Прячет все окна программы, нынешние и будущие, или возвращает их.</summary>
    /// <param name="hidden">Прятать ли.</param>
    public void Set(bool hidden)
    {
        if (hidden == (_hook != 0)) return;

        if (hidden) _hook = SetWinEventHook(ObjectShow, ObjectShow, 0, _shown, (uint)Environment.ProcessId, 0, 0);
        else Dispose();

        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var process);
            if (process == Environment.ProcessId) WindowCapture.Hide(window, hidden);
            return true;
        }, 0);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_hook != 0) UnhookWinEvent(_hook);
        _hook = 0;
    }

    private void OnShown(nint hook, uint kind, nint window, int objectId, int childId, uint thread, uint time)
    {
        // Событие приходит чуть позже: защиту уже могли выключить. Нулевой objectId значит само окно, а не его часть.
        if (_hook != 0 && objectId == 0 && window != 0 && GetAncestor(window, RootAncestor) == window) WindowCapture.Hide(window, true);
    }

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, EventCallback callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowCallback callback, nint parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint kind);
}
