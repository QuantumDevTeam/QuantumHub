using System.Diagnostics;
using System.Runtime.InteropServices;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Activity;

/// <summary>Окно в фокусе. Ответ window.current и тело события activity.window.changed.</summary>
/// <param name="Process">Имя процесса.</param>
/// <param name="Title">Заголовок. Пусто, если он отключён настройкой.</param>
/// <param name="ProcessId">Id процесса.</param>
/// <param name="UnixMs">Когда окно стало активным.</param>
public sealed record ForegroundWindow(string Process, string Title, int ProcessId, long UnixMs);

/// <summary>Запрос process.watch и process.list.</summary>
/// <param name="Names">Имена процессов без .exe.</param>
public sealed record ProcessNames(string[] Names);

/// <summary>Ответ idle.get и тело события activity.idle.changed.</summary>
/// <param name="IdleSeconds">Сколько секунд не было ввода.</param>
/// <param name="IsIdle">Отошёл ли пользователь: ввода нет дольше срока из настроек и не запущен VR.</param>
public sealed record IdleState(double IdleSeconds, bool IsIdle);

/// <summary>Ответ vr.get и тело события activity.vr.changed.</summary>
/// <param name="Active">Запущен ли VR.</param>
public sealed record VrState(bool Active);

/// <summary>
/// Смотрит за активностью пользователя и предоставляет её как возможность user.activity. Смену окна и заголовка
/// сообщает сама Windows, а процессы и простой проверяются таймером раз в две секунды.
/// </summary>
[HubPlugin]
public sealed class ActivityPlugin : IHubPlugin, IUiProvider
{
    /// <summary>Топик смены активного окна.</summary>
    public const string WindowTopic = "activity.window.changed";

    /// <summary>Топик смены заголовка у активного окна.</summary>
    public const string TitleTopic = "activity.title.changed";

    /// <summary>Топик запуска и закрытия наблюдаемого процесса.</summary>
    public const string ProcessTopic = "activity.process.changed";

    /// <summary>Топик ухода и возвращения пользователя.</summary>
    public const string IdleTopic = "activity.idle.changed";

    /// <summary>Топик запуска и закрытия VR.</summary>
    public const string VrTopic = "activity.vr.changed";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly ProcessWatcher _processes = new();
    private readonly IdleTracker _idle = new();
    private IPluginContext _context = null!;
    private WindowWatcher? _window;
    private int _switches;
    private bool _vrActive;
    private CancellationTokenSource? _stop;
    private Task? _loop;

    /// <inheritdoc/>
    public Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        context.Bus.Handle("window.current", (_, _) => ValueTask.FromResult(HubPayload.Json(_window?.Current)));
        context.Bus.Handle("vr.get", (_, _) => ValueTask.FromResult(HubPayload.Json(new VrState(IsVrRunning()))));
        context.Bus.Handle("idle.get", (_, _) => ValueTask.FromResult(HubPayload.Json(ReadIdle(IsVrRunning()))));
        context.Bus.Handle("process.list", (request, _) =>
        {
            var names = request.Payload.AsJson<ProcessNames>()?.Names ?? [];
            return ValueTask.FromResult(HubPayload.Json(new ProcessNames(names.Where(IsRunning).ToArray())));
        });
        context.Bus.Handle("process.watch", (request, _) =>
        {
            _processes.Watch(request.Payload.AsJson<ProcessNames>()?.Names ?? []);
            return ValueTask.FromResult(HubPayload.Empty);
        });

        _window = new WindowWatcher(() => context.Config.Get("includeTitle", true), OnWindow, OnTitle,
            ex => context.Logger.Error(Loc.T("Не удалось прочитать активное окно", "Could not read the active window"), ex));
        _window.Start(token);

        _stop = new CancellationTokenSource();
        _loop = Task.Run(() => PollLoopAsync(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>Завершает поток хука и опрос. После этого код плагина можно выгружать.</summary>
    /// <param name="token">Отмена.</param>
    public async Task StopAsync(CancellationToken token)
    {
        _window?.Dispose();
        if (_stop is not null) await _stop.CancelAsync();
        if (_loop is not null) await _loop;
    }

    private async Task PollLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(PollInterval, token);
                foreach (var change in _processes.Poll(IsRunning))
                {
                    _context.Logger.Info($"{change.Name}: {(change.Running ? Loc.T("запущен", "running") : Loc.T("закрыт", "closed"))}");
                    _ = _context.Bus.PublishAsync(ProcessTopic, HubPayload.Json(change), token);
                }

                var vr = IsVrRunning();
                _context.Ui.Set("vr", vr ? Loc.T("запущен", "running") : Loc.T("не запущен", "not running"));
                if (vr != _vrActive)
                {
                    _vrActive = vr;
                    _ = _context.Bus.PublishAsync(VrTopic, HubPayload.Json(new VrState(vr)), token);
                }

                var idle = ReadIdle(vr);
                _context.Ui.Set("idle", idle.IsIdle ? Loc.T("отошёл", "away") : Loc.T("за компьютером", "at the computer"));
                if (_idle.Update(idle.IsIdle))
                    _ = _context.Bus.PublishAsync(IdleTopic, HubPayload.Json(idle), token);
            }
        }
        catch (OperationCanceledException)
        {
            // Плагин останавливается.
        }
    }

    private bool IsVrRunning() => _context.Config.Get("vrProcesses", new List<string>())!.Any(IsRunning);

    private TimeSpan IdleThreshold() => TimeSpan.FromSeconds(_context.Config.Get("idleSeconds", 300d));

    // #<UNRV>
    private IdleState ReadIdle(bool vr)
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        var seconds = GetLastInputInfo(ref info) ? (uint)Environment.TickCount - info.Time : 0;
        var idle = TimeSpan.FromMilliseconds(seconds);
        return new IdleState(idle.TotalSeconds, IdleTracker.IsAway(idle, IdleThreshold(), vr));
    }

    private static bool IsRunning(string name)
    {
        // В настройке имя могут написать и как vrserver.exe, а система ищет без расширения.
        var bare = name.Trim();
        if (bare.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) bare = bare[..^4];
        if (bare.Length == 0) return false;

        var processes = Process.GetProcessesByName(bare);
        var found = processes.Length > 0;
        foreach (var process in processes) process.Dispose();
        return found;
    }

    // #<UNRV>
    private void OnWindow(ForegroundWindow window)
    {
        _context.Ui.Set("process", window.Process);
        _context.Ui.Set("title", window.Title);
        _context.Ui.Set("switches", Interlocked.Increment(ref _switches).ToString());
        _ = _context.Bus.PublishAsync(WindowTopic, HubPayload.Json(window));
    }

    // #<UNRV>
    private void OnTitle(ForegroundWindow window)
    {
        _context.Ui.Set("title", window.Title);
        _ = _context.Bus.PublishAsync(TitleTopic, HubPayload.Json(window));
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        yield return Ui.Page("main", Loc.T("Сейчас", "Now"), "E7C4",
            Ui.KeyValue(Loc.T("Процесс", "Process"), "process"),
            Ui.KeyValue(Loc.T("Заголовок", "Title"), "title"),
            Ui.KeyValue(Loc.T("Пользователь", "User"), "idle"),
            Ui.KeyValue("VR", "vr"),
            Ui.KeyValue(Loc.T("Переключений", "Switches"), "switches"));
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
    }

    /// <summary>Структура LASTINPUTINFO из WinAPI.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
}
