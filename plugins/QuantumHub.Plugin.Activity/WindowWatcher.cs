// #<UNRV>
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace QuantumHub.Plugin.Activity;

/// <summary>
/// Следит за активным окном и его заголовком. Обо всём сообщает сама Windows, опроса нет.
/// Все события приходят в одном собственном потоке.
/// </summary>
public sealed class WindowWatcher : IDisposable
{
    private const uint EventSystemForeground = 0x0003;
    private const uint EventObjectNameChange = 0x800C;
    private const uint WinEventOutOfContext = 0;
    private const uint WmQuit = 0x0012;
    private const uint WmTimer = 0x0113;

    private static readonly TimeSpan TitlePause = TimeSpan.FromMilliseconds(500);

    private readonly Func<bool> _includeTitle;
    private readonly Action<ForegroundWindow> _windowChanged;
    private readonly Action<ForegroundWindow> _titleChanged;
    private readonly Action<Exception> _failed;
    private readonly nint _onlyWindow;
    private readonly TitleTracker _titles = new(TitlePause);
    private volatile ForegroundWindow? _current;
    private nint _window;
    private nuint _timer;
    private Thread? _thread;
    private uint _threadId;

    /// <summary>Создаёт наблюдателя. Работать он начинает в <see cref="Start"/>.</summary>
    /// <param name="includeTitle">Можно ли сейчас читать заголовки.</param>
    /// <param name="windowChanged">Активным стало другое окно.</param>
    /// <param name="titleChanged">Окно то же, а заголовок новый.</param>
    /// <param name="failed">Окно прочитать не удалось.</param>
    /// <param name="onlyWindow">Следить только за этим окном, а не за активным. Нужно тестам, чтобы не забирать фокус.</param>
    public WindowWatcher(Func<bool> includeTitle, Action<ForegroundWindow> windowChanged,
        Action<ForegroundWindow> titleChanged, Action<Exception> failed, nint onlyWindow = 0)
    {
        _includeTitle = includeTitle;
        _windowChanged = windowChanged;
        _titleChanged = titleChanged;
        _failed = failed;
        _onlyWindow = onlyWindow;
    }

    /// <summary>Активное окно. <see langword="null"/>, пока ни одного не прочитали.</summary>
    public ForegroundWindow? Current => _current;

    /// <summary>Запускает наблюдение и ждёт, пока оно заработает и прочитает текущее окно.</summary>
    /// <param name="token">Отмена.</param>
    public void Start(CancellationToken token)
    {
        // События приходят через очередь сообщений потока, поставившего хук, поэтому ему нужен свой цикл сообщений.
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "Activity hook" };
        _thread.Start();
        ready.Wait(token);
    }

    /// <summary>Завершает поток наблюдения. После этого код плагина можно выгружать.</summary>
    public void Dispose()
    {
        if (_thread is null) return;
        PostThreadMessage(_threadId, WmQuit, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(2));
        _thread = null;
    }

    private static TimeSpan Now => TimeSpan.FromMilliseconds(Environment.TickCount64);

    private void Loop(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        // Хранится до конца цикла: сборщик мусора не должен собрать то, что вызывает нативный код.
        WinEventProc callback = OnEvent;
        var windows = _onlyWindow == 0 ? Hook(EventSystemForeground, callback) : 0;
        var names = Hook(EventObjectNameChange, callback);

        // Заставляет очередь появиться, чтобы остановка сразу после запуска не потерялась.
        PeekMessage(out _, 0, 0, 0, 0);
        OnWindow(_onlyWindow == 0 ? GetForegroundWindow() : _onlyWindow);
        ready.Set();

        while (GetMessage(out var message, 0, 0, 0) > 0)
        {
            if (message.Id == WmTimer && message.Window == 0)
            {
                OnTitle();
                continue;
            }

            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }

        StopTimer();
        if (windows != 0) UnhookWinEvent(windows);
        UnhookWinEvent(names);
        GC.KeepAlive(callback);
    }

    private static nint Hook(uint id, WinEventProc callback) =>
        SetWinEventHook(id, id, 0, callback, 0, 0, WinEventOutOfContext);

    private void OnEvent(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time)
    {
        if (eventType == EventSystemForeground) OnWindow(window);
        // Имена меняются у всех окон системы и у всего внутри них, а нужен только заголовок активного.
        else if (window == _window && objectId == 0 && childId == 0) OnTitle();
    }

    /// <summary>Обрабатывает смену окна.</summary>
    private void OnWindow(nint window)
    {
        try
        {
            GetWindowThreadProcessId(window, out var pid);
            if (pid == 0) return;

            string process;
            try
            {
                using var info = Process.GetProcessById((int)pid);
                process = info.ProcessName;
            }
            catch (ArgumentException)
            {
                return; // Процесс уже завершился.
            }

            StopTimer();
            var title = _includeTitle() ? ReadTitle(window) : string.Empty;
            var current = new ForegroundWindow(process, title, (int)pid, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            _window = window;
            _titles.Reset(title);
            _current = current;
            _windowChanged(current);
        }
        catch (Exception ex)
        {
            _failed(ex);
        }
    }

    /// <summary>Обрабатывает новый заголовок активного окна: сразу или, если они идут слишком часто, после паузы.</summary>
    private void OnTitle()
    {
        try
        {
            StopTimer();
            if (_current is not { } current || !_includeTitle()) return;

            var title = ReadTitle(_window);
            if (_titles.Check(title, Now) is not { } wait) return;
            if (wait > TimeSpan.Zero)
            {
                _timer = SetTimer(0, 0, (uint)Math.Ceiling(wait.TotalMilliseconds), 0);
                return;
            }

            _current = current = current with { Title = title };
            _titleChanged(current);
        }
        catch (Exception ex)
        {
            _failed(ex);
        }
    }

    private void StopTimer()
    {
        if (_timer == 0) return;
        KillTimer(0, _timer);
        _timer = 0;
    }

    private static string ReadTitle(nint window)
    {
        var buffer = new StringBuilder(512);
        GetWindowText(window, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    /// <summary>Сигнатура колбэка SetWinEventHook.</summary>
    private delegate void WinEventProc(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time);

    /// <summary>Структура MSG из WinAPI.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")] private static extern int GetWindowText(nint window, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern nuint SetTimer(nint window, nuint id, uint milliseconds, nint callback);
    [DllImport("user32.dll")] private static extern bool KillTimer(nint window, nuint id);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out Message message, nint window, uint min, uint max);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] private static extern bool PeekMessage(out Message message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern nint DispatchMessage(ref Message message);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] private static extern bool PostThreadMessage(uint thread, uint message, nuint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
