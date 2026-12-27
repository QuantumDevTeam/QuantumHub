using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;
using QuantumHub.ProtoMemProtocol;

namespace QuantumHub.PresenceHud;

/// <summary>Активный статус. Копия записи из плагина: общий только формат JSON.</summary>
public sealed record PresenceItem(string Id, string Label, string Color, long SinceUnixMs);

/// <summary>Настройки строки.</summary>
public sealed record PresenceHudSettings(int MarginRight, int MarginBottom, int MaxBadges, bool HideInFullscreen, bool HideFromCapture = false);

/// <summary>Снимок состояния, который присылает плагин.</summary>
public sealed record PresenceSnapshot(
    bool Enabled,
    PresenceItem? Primary,
    List<PresenceItem> Badges,
    long ChangedUnixMs,
    PresenceHudSettings Hud);

/// <summary>
/// Внешняя часть Presence. Подключается к хабу и рисует строку над панелью задач.
/// Если хаб пропал, закрывается: без него показывать нечего.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var index = Array.IndexOf(args, "--instance");
        var instance = index >= 0 && index + 1 < args.Length ? args[index + 1] : HubEndpoint.DefaultInstance;

        using var single = new Mutex(true, $@"Local\QuantumHub.PresenceHud.{instance}", out var isFirst);
        if (!isFirst) return 1;

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.DispatcherUnhandledException += (_, e) =>
        {
            Log(e.Exception.ToString());
            e.Handled = true;
        };

        var hud = new PresenceHudWindow();
        application.Startup += async (_, _) => await ConnectAsync(instance, hud, application.Dispatcher);
        application.Run();
        return 0;
    }

    private static async Task ConnectAsync(string instance, PresenceHudWindow hud, Dispatcher dispatcher)
    {
        try
        {
            var client = await HubClient.ConnectAsync(new HubClientOptions
            {
                ClientId = "qh.presence.hud",
                DisplayName = "Presence HUD",
                Version = "1.0.0",
                Endpoint = new HubEndpoint(instance),
            });

            client.Disconnected += () => dispatcher.BeginInvoke(() => Application.Current.Shutdown());
            await client.SubscribeAsync("presence.changed", e => Apply(e.Payload, hud, dispatcher));

            try
            {
                var current = await client.CallAsync("cap:user.presence", "presence.get",
                    timeout: TimeSpan.FromSeconds(2));
                Apply(current, hud, dispatcher);
            }
            catch (HubCallException)
            {
                // Плагин ещё не готов: строка появится с первым presence.changed.
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or HubCallException or HubRejectedException or JsonException)
        {
            Application.Current.Shutdown();
        }
    }

    private static void Apply(HubPayload payload, PresenceHudWindow hud, Dispatcher dispatcher)
    {
        if (payload.AsJson<PresenceSnapshot>() is not { } snapshot) return;
        dispatcher.BeginInvoke(() => hud.Update(snapshot));
    }

    private static void Log(string message)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "QuantumHub", "logs", "presence-hud.log");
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
