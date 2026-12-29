// #<UNRV>
using System.IO;
using System.Text.Json;
using System.Windows;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Ui;
using QuantumHub.ProtoMemProtocol;

namespace QuantumHub.Waiter;

/// <summary>
/// Внешняя часть Waiter: окно с текстом и поле ввода. Состояние хранит плагин, он же запускает и закрывает это приложение.
/// </summary>
internal static class Program
{
    private const string Plugin = "qh.waiter";

    private static HubClient? _client;
    private static WaiterWindow? _window;
    private static AskWindow? _ask;
    private static int _asked;

    [STAThread]
    private static int Main(string[] args)
    {
        var instance = Value(args, "--instance") ?? HubEndpoint.DefaultInstance;
        if (Value(args, "--language") is { } language) Loc.Language = language;

        using var single = new Mutex(true, $@"Local\QuantumHub.Waiter.{instance}", out var isFirst);
        if (!isFirst) return 1;

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.DispatcherUnhandledException += (_, e) =>
        {
            Log(e.Exception.ToString());
            e.Handled = true;
        };
        application.Startup += async (_, _) => await ConnectAsync(instance);
        application.Run();
        return 0;
    }

    private static string? Value(string[] args, string name) =>
        Array.IndexOf(args, name) is var index and >= 0 && index + 1 < args.Length ? args[index + 1] : null;

    private static async Task ConnectAsync(string instance)
    {
        var dispatcher = Application.Current.Dispatcher;
        try
        {
            _client = await HubClient.ConnectAsync(new HubClientOptions
            {
                ClientId = "qh.waiter.window",
                DisplayName = "Waiter window",
                Version = "1.0.0",
                Endpoint = new HubEndpoint(instance),
            });
            _client.Disconnected += () => dispatcher.BeginInvoke(() => Application.Current.Shutdown());
            await _client.SubscribeAsync("waiter.changed", e => dispatcher.BeginInvoke(() => Apply(e.Payload)));
            Apply(await _client.CallAsync(Plugin, "waiter.get", timeout: TimeSpan.FromSeconds(5)));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or HubCallException or HubRejectedException or JsonException)
        {
            Log(ex.Message);
            Application.Current.Shutdown();
        }
    }

    private static void Apply(HubPayload payload)
    {
        if (payload.AsJson<WaiterSnapshot>() is not { } snapshot) return;

        if (snapshot.Visible)
        {
            _window ??= new WaiterWindow(() => Send("waiter.ask"), () => Send("waiter.hide"));
            _window.Update(snapshot);
            if (!_window.IsVisible)
            {
                _window.Show();
                // Плагину нужен pid, чтобы показать это окно в Discord.
                Send("waiter.opened", HubPayload.Json(Environment.ProcessId));
            }
        }
        else
        {
            _window?.Hide();
        }

        if (snapshot.Asking == 0)
        {
            _ask?.Dismiss();
            _ask = null;
        }
        else if (snapshot.Asking != _asked)
        {
            _asked = snapshot.Asking;
            _ask ??= new AskWindow(snapshot.Text, text => Send("waiter.show", HubPayload.Text(text)), () => Send("waiter.cancel"));
            _ask.Summon();
        }
    }

    private static async void Send(string method, HubPayload payload = default)
    {
        try
        {
            if (_client is not null) await _client.CallAsync(Plugin, method, payload == default ? HubPayload.Empty : payload);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or HubCallException or ObjectDisposedException)
        {
            Log($"{method}: {ex.Message}");
        }
    }

    private static void Log(string message)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuantumHub", "logs", "waiter.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // С ошибкой журнала уже ничего разумного не сделать.
        }
    }
}
