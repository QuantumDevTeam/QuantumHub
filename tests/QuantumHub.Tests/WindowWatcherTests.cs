// #<UNRV>
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using QuantumHub.Plugin.Activity;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Настоящие события Windows на своём невидимом окне: фокус пользователя тесты не трогают.</summary>
public class WindowWatcherTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public void Reports_a_new_title_without_a_window_switch()
    {
        using var window = new HiddenWindow("first");
        using var titles = new BlockingCollection<ForegroundWindow>();
        var switches = 0;
        using var watcher = new WindowWatcher(() => true, _ => switches++, titles.Add, ex => throw ex, window.Handle);
        watcher.Start(CancellationToken.None);
        var before = watcher.Current!;

        window.Title = "second";

        Assert.True(titles.TryTake(out var changed, Timeout));
        Assert.Equal("first", before.Title);
        Assert.Equal(before with { Title = "second" }, changed);
        Assert.Equal("second", watcher.Current!.Title);
        Assert.Equal(1, switches);
    }

    [Fact]
    public void A_burst_of_titles_ends_with_the_last_one()
    {
        using var window = new HiddenWindow("start");
        using var titles = new BlockingCollection<ForegroundWindow>();
        using var watcher = new WindowWatcher(() => true, _ => { }, titles.Add, ex => throw ex, window.Handle);
        watcher.Start(CancellationToken.None);

        for (var i = 1; i <= 100; i++) window.Title = $"title {i}";

        var seen = new List<string>();
        while (seen.LastOrDefault() != "title 100" && titles.TryTake(out var changed, Timeout)) seen.Add(changed.Title);
        Assert.Equal("title 100", seen.Last());
        Assert.True(seen.Count < 20, $"{seen.Count} events for 100 titles");
    }

    [Fact]
    public void Does_not_read_titles_when_they_are_turned_off()
    {
        using var window = new HiddenWindow("private");
        using var titles = new BlockingCollection<ForegroundWindow>();
        using var watcher = new WindowWatcher(() => false, _ => { }, titles.Add, ex => throw ex, window.Handle);
        watcher.Start(CancellationToken.None);

        window.Title = "also private";

        Assert.False(titles.TryTake(out _, TimeSpan.FromMilliseconds(700)));
        Assert.Equal(string.Empty, watcher.Current!.Title);
    }

    /// <summary>Окно, которое никогда не показывают. У него свой поток с циклом сообщений, как у настоящей программы.</summary>
    private sealed class HiddenWindow : IDisposable
    {
        private const uint WmQuit = 0x0012;

        private readonly Thread _thread;
        // Хранится в поле: сборщик мусора не должен собрать то, что вызывает нативный код.
        private readonly WndProc _procedure = DefWindowProc;
        private uint _threadId;

        public HiddenWindow(string title)
        {
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                _threadId = GetCurrentThreadId();
                // Нужен свой класс: готовый STATIC о смене текста не сообщает.
                var windowClass = new WindowClass
                {
                    Size = (uint)Marshal.SizeOf<WindowClass>(),
                    Procedure = Marshal.GetFunctionPointerForDelegate(_procedure),
                    ClassName = $"QuantumHubTest{Guid.NewGuid():N}",
                };
                RegisterClassEx(ref windowClass);
                Handle = CreateWindowEx(0, windowClass.ClassName, title, 0, 0, 0, 0, 0, 0, 0, 0, 0);
                ready.Set();
                while (GetMessage(out var message, 0, 0, 0) > 0) DispatchMessage(ref message);
                DestroyWindow(Handle);
            }) { IsBackground = true };
            _thread.Start();
            ready.Wait();
            Assert.NotEqual(0, Handle);
        }

        public nint Handle { get; private set; }

        public string Title
        {
            set => SetWindowText(Handle, value);
        }

        public void Dispose()
        {
            PostThreadMessage(_threadId, WmQuit, 0, 0);
            _thread.Join(Timeout);
        }

        private delegate nint WndProc(nint window, uint message, nuint wParam, nint lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowClass
        {
            public uint Size;
            public uint Style;
            public nint Procedure;
            public int ClassExtra;
            public int WindowExtra;
            public nint Instance;
            public nint Icon;
            public nint Cursor;
            public nint Background;
            public string? MenuName;
            public string ClassName;
            public nint IconSmall;
        }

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

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterClassExW")] private static extern ushort RegisterClassEx(ref WindowClass windowClass);
        [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] private static extern nint DefWindowProc(nint window, uint message, nuint wParam, nint lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")] private static extern nint CreateWindowEx(uint exStyle, string className, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SetWindowTextW")] private static extern bool SetWindowText(nint window, string text);
        [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out Message message, nint window, uint min, uint max);
        [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern nint DispatchMessage(ref Message message);
        [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] private static extern bool PostThreadMessage(uint thread, uint message, nuint wParam, nint lParam);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    }
}
