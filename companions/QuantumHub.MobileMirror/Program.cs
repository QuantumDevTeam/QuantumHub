using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;
using QuantumHub.ProtoMemProtocol;
using Forms = System.Windows.Forms;

namespace QuantumHub.MobileMirror;

/// <summary>
/// Что показать: поток кадров телефона. Общий формат для всех плагинов-аппов qh.mobile, которые хотят окно: экран,
/// камера и всё, что появится потом.
/// </summary>
/// <param name="Owner">Id плагина: ему уходят view.close, view.open и view.command.</param>
/// <param name="Key">Ключ показа у этого плагина, обычно id телефона.</param>
/// <param name="Title">Заголовок окна.</param>
/// <param name="Topic">Топик кадров.</param>
/// <param name="Width">Ширина кадра.</param>
/// <param name="Height">Высота кадра.</param>
/// <param name="Rotation">На сколько градусов повернуть кадр по часовой.</param>
/// <param name="Mirror">Отразить по горизонтали: для фронтальной камеры.</param>
/// <param name="AudioTopic">Топик звука или <see langword="null"/>.</param>
/// <param name="AudioFormat">Формат звука: audio/pcm;rate=…;channels=…;bits=16.</param>
/// <param name="Kind">screen или camera: от этого зависят значки.</param>
/// <param name="Commands">Свои кнопки аппа, например switch. Нажатие уходит в view.command.</param>
public sealed record MobileView(string Owner, string Key, string Title, string Topic, int Width, int Height, int Rotation = 0,
    bool Mirror = false, string? AudioTopic = null, string? AudioFormat = null, string? Kind = null, IReadOnlyList<string>? Commands = null);

/// <summary>Показ закончился.</summary>
/// <param name="Owner">Id плагина.</param>
/// <param name="Key">Ключ показа.</param>
public sealed record MobileViewClosed(string Owner, string Key);

/// <summary>
/// Внешняя часть аппов qh.mobile: окно на каждый показ и значок в трее. Крестик прячет окно, показ идёт дальше; из трея
/// окно можно вернуть, показ отключить и подключить снова или выйти совсем. Хаб пропал — приложение выходит.
/// </summary>
internal static class Program
{
    /// <summary>Плагин объявил показ.</summary>
    public const string OpenedTopic = "mobile.view.opened";
    /// <summary>Плагин закончил показ.</summary>
    public const string ClosedTopic = "mobile.view.closed";
    /// <summary>Окно запустилось: плагины в ответ объявляют свои показы заново.</summary>
    public const string ReadyTopic = "mobile.view.ready";

    private static readonly Dictionary<(string, string), ViewWindow> Windows = [];
    private static Forms.NotifyIcon? _tray;
    private static HubClient? _client;

    [STAThread]
    private static int Main(string[] args)
    {
        var index = Array.IndexOf(args, "--instance");
        var instance = index >= 0 && index + 1 < args.Length ? args[index + 1] : HubEndpoint.DefaultInstance;
        var language = Array.IndexOf(args, "--language") is var l and >= 0 && l + 1 < args.Length ? args[l + 1] : null;
        Text.Russian = language is null ? System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" : language == "ru";

        // Exe один на все аппы: каждый кладёт свою копию, а работает первая запущенная.
        using var single = new Mutex(true, $@"Local\QuantumHub.MobileMirror.{instance}", out var isFirst);
        if (!isFirst) return 1;

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.DispatcherUnhandledException += (_, e) =>
        {
            Log(e.Exception.ToString());
            e.Handled = true;
        };
        application.Startup += async (_, _) =>
        {
            CreateTray();
            await ConnectAsync(instance, application.Dispatcher);
        };
        application.Exit += (_, _) => _tray?.Dispose();
        application.Run();
        return 0;
    }

    private static void CreateTray()
    {
        _tray = new Forms.NotifyIcon
        {
            Text = "QuantumHub Mobile",
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip(),
        };
        _tray.ContextMenuStrip.Opening += (_, _) => FillMenu(_tray.ContextMenuStrip);
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ShowAll();
        };
        FillMenu(_tray.ContextMenuStrip);
    }

    /// <summary>Меню собирается заново при каждом открытии: показы приходят и уходят.</summary>
    private static void FillMenu(Forms.ContextMenuStrip menu)
    {
        menu.Items.Clear();
        foreach (var window in Windows.Values.ToList())
        {
            var item = new Forms.ToolStripMenuItem(window.View.Title + (window.IsLive ? string.Empty : Text.T(" (остановлено)", " (stopped)")));
            item.DropDownItems.Add(Text.T("Показать окно", "Show window"), null, (_, _) => window.Reveal());
            item.DropDownItems.Add(window.IsLive ? Text.T("Отключить", "Disconnect") : Text.T("Подключить", "Connect"), null, (_, _) => window.ToggleLive());
            item.DropDownItems.Add(Text.T("Закрыть", "Close"), null, (_, _) => window.Dismiss());
            menu.Items.Add(item);
        }
        if (Windows.Count == 0) menu.Items.Add(new Forms.ToolStripMenuItem(Text.T("Нет показов", "Nothing shown")) { Enabled = false });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Text.T("Выйти и всё остановить", "Exit and stop everything"), null, (_, _) => ExitAll());
    }

    private static void ShowAll()
    {
        foreach (var window in Windows.Values) window.Reveal();
    }

    private static void ExitAll()
    {
        foreach (var window in Windows.Values.ToList()) window.Dismiss();
        Application.Current.Shutdown();
    }

    private static async Task ConnectAsync(string instance, Dispatcher dispatcher)
    {
        try
        {
            var client = _client = await HubClient.ConnectAsync(new HubClientOptions
            {
                ClientId = "qh.mobile.viewer",
                DisplayName = "Mobile viewer",
                Endpoint = new HubEndpoint(instance),
            });
            client.Disconnected += () => dispatcher.BeginInvoke(() => Application.Current.Shutdown());

            await client.SubscribeAsync(OpenedTopic, e =>
            {
                if (e.Payload.AsJson<MobileView>() is { } view) dispatcher.BeginInvoke(() => Open(client, view));
            });
            await client.SubscribeAsync(ClosedTopic, e =>
            {
                if (e.Payload.AsJson<MobileViewClosed>() is { } closed) dispatcher.BeginInvoke(() => Stopped(closed.Owner, closed.Key));
            });
            await client.PublishAsync(ReadyTopic);

            // Кто хотел окно, ответит сразу. Если никто, запустили зря.
            await Task.Delay(3000);
            if (Windows.Count == 0) Application.Current.Shutdown();
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or HubCallException or HubRejectedException or JsonException)
        {
            Log(ex.ToString());
            Application.Current.Shutdown();
        }
    }

    /// <summary>Тот же показ, например после переключения камеры, остаётся в том же окне.</summary>
    private static void Open(HubClient client, MobileView view)
    {
        var id = (view.Owner, view.Key);
        if (Windows.TryGetValue(id, out var existing))
        {
            existing.Attach(view);
            existing.Reveal();
            return;
        }

        var window = new ViewWindow(client, view);
        Windows[id] = window;
        window.Dismissed += () =>
        {
            if (Windows.GetValueOrDefault(id) == window) Windows.Remove(id);
            if (Windows.Count == 0) Application.Current.Shutdown();
        };
        window.Reveal();
        if (Windows.Count == 1) _tray?.ShowBalloonTip(3000, view.Title, Text.T("Крестик прячет окно в трей, показ идёт дальше.", "The close button hides the window to the tray; sharing goes on."), Forms.ToolTipIcon.None);
    }

    private static void Stopped(string owner, string key)
    {
        if (Windows.TryGetValue((owner, key), out var window)) window.Detach();
    }

    /// <summary>Журнал: окна для ошибок нет.</summary>
    internal static void Log(string message)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuantumHub", "logs", "mobile-viewer.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Тексты на языке хаба.</summary>
internal static class Text
{
    public static bool Russian { get; set; } = true;

    public static string T(string ru, string en) => Russian ? ru : en;
}
