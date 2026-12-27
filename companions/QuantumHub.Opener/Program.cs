// #<UNRV>
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;
using QuantumHub.ProtoMemProtocol;

namespace QuantumHub.Opener;

/// <summary>
/// Программа, которую Windows запускает по щелчку на файле или ссылке плагина. Отдаёт их плагину и закрывается.
/// Выключенный хаб сначала запускает.
/// </summary>
internal static class Program
{
    private const string ServiceExe = "QuantumHub.Service.exe";
    private const uint IconWarning = 0x30;
    private const uint AnyProcess = unchecked((uint)-1);

    /// <summary>Сколько ждать запуска хаба.</summary>
    private static readonly TimeSpan HubWait = TimeSpan.FromSeconds(30);

    private static async Task<int> Main(string[] args)
    {
        Loc.Language = Loc.Resolve(Loc.Auto, CultureInfo.CurrentUICulture);
        if (OpenRequest.Parse(args, HubEndpoint.DefaultInstance) is not { } request)
            return Fail(Loc.T("Эту программу запускает Windows, когда ты открываешь файл плагина QuantumHub.", "Windows runs this program when you open a file of a QuantumHub plugin."));

        try
        {
            // Щелчок сделал активными нас. Передаём это право дальше, иначе окно плагина открылось бы под проводником.
            AllowSetForegroundWindow(AnyProcess);
            await using var client = await ConnectAsync(request.Instance);
            var payload = request.IsUrl
                ? HubPayload.Proto(new SchemeOpenRequest { Url = request.Target })
                : HubPayload.Proto(new FileOpenRequest { Path = Path.GetFullPath(request.Target) });
            await client.CallAsync(request.Plugin, request.IsUrl ? OpenMethods.Scheme : OpenMethods.File, payload);
            return 0;
        }
        catch (Exception ex) when (ex is HubCallException or HubRejectedException or IOException or TimeoutException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return Fail(Loc.T($"Не получилось открыть {request.Target}\n\n{ex.Message}", $"Could not open {request.Target}\n\n{ex.Message}"));
        }
    }

    private static async Task<HubClient> ConnectAsync(string instance)
    {
        var options = new HubClientOptions
        {
            ClientId = $"qh.files.opener.{Environment.ProcessId}",
            DisplayName = "QuantumHub Opener",
            Endpoint = new HubEndpoint(instance),
            ConnectTimeout = TimeSpan.FromMilliseconds(300),
        };

        var deadline = DateTime.UtcNow + HubWait;
        for (var started = false; ; started = true)
        {
            try
            {
                return await HubClient.ConnectAsync(options);
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException && DateTime.UtcNow < deadline)
            {
                if (!started) StartHub(instance);
                await Task.Delay(200);
            }
        }
    }

    private static void StartHub(string instance)
    {
        var folder = AppContext.BaseDirectory;
        while (folder is not null && !File.Exists(Path.Combine(folder, ServiceExe))) folder = Path.GetDirectoryName(folder);
        if (folder is null) throw new FileNotFoundException(Loc.T("Хаб не запущен, и рядом его нет.", "The hub is not running and was not found nearby."));

        var start = new ProcessStartInfo(Path.Combine(folder, ServiceExe)) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder };
        start.ArgumentList.Add("--watch");
        if (instance != HubEndpoint.DefaultInstance)
        {
            start.ArgumentList.Add("--instance");
            start.ArgumentList.Add(instance);
        }

        Process.Start(start)?.Dispose();
    }

    private static int Fail(string message)
    {
        MessageBox(0, message, "QuantumHub", IconWarning);
        return 1;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    private static extern int MessageBox(nint owner, string text, string title, uint type);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint process);
}
