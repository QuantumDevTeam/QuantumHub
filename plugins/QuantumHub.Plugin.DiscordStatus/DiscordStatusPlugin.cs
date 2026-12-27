using System.Text.Json.Nodes;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.DiscordStatus;

/// <summary>
/// Свой статус в Discord из настроек: один апп для конвейера плагина Discord. Сам с Discord не говорит, а только
/// регистрирует апп и сообщает, что показывать. По нему удобно писать новые аппы: всё общение с Discord здесь —
/// три вызова возможности discord.presence.
/// </summary>
[HubPlugin]
public sealed class DiscordStatusPlugin : IHubPlugin, IDependencyAware, IUiProvider
{
    private const string Presence = "cap:discord.presence";

    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _sync = new(1, 1);
    private IPluginContext _context = null!;
    private DateTimeOffset _started;

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _started = DateTimeOffset.UtcNow;
        context.Config.Changed += OnConfigChanged;
        await SyncAsync(token);
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        _context.Config.Changed -= OnConfigChanged;

        // Плагин Discord и сам уберёт апп, когда увидит остановку, но так статус пропадает сразу.
        try
        {
            await _context.Bus.CallAsync(Presence, "app.unregister", HubPayload.Json(new { }), CallTimeout, token);
        }
        catch (Exception ex) when (ex is HubCallException or OperationCanceledException)
        {
            // Плагина Discord уже нет.
        }
    }

    /// <summary>Плагин Discord перезапущен и забыл все аппы: регистрируемся заново.</summary>
    /// <inheritdoc/>
    public Task OnDependencyRestartedAsync(string providerId, CancellationToken token) => SyncAsync(token);

    private void OnConfigChanged(string key) => _ = SyncAsync(CancellationToken.None);

    private StatusOptions ReadOptions()
    {
        var config = _context.Config;
        return new StatusOptions(
            config.Get("clientId", string.Empty)!.Trim(),
            config.Get("slot", "playing")!,
            config.Get("details", string.Empty)!,
            config.Get("state", string.Empty)!,
            config.Get("largeImage", string.Empty)!,
            config.Get("largeText", string.Empty)!,
            config.Get("smallImage", string.Empty)!,
            config.Get("smallText", string.Empty)!,
            config.Get("showElapsed", true),
            config.Get("durationSeconds", 0d));
    }

    /// <summary>Приводит апп в плагине Discord к настройкам. Вызовы идут по одному, чтобы быстрые правки не перепутались.</summary>
    private async Task SyncAsync(CancellationToken token)
    {
        await _sync.WaitAsync(token);
        try
        {
            var options = ReadOptions();
            if (options.ClientId.Length == 0)
            {
                await _context.Bus.CallAsync(Presence, "app.unregister", HubPayload.Json(new { }), CallTimeout, token);
                Show(UiLevel.Warning, Loc.T("Укажи Client ID своего приложения Discord в настройках", "Set the Client ID of your Discord application in the settings"));
                return;
            }

            await _context.Bus.CallAsync(Presence, "app.register", HubPayload.Json(new
            {
                name = _context.Manifest.Name,
                clientId = options.ClientId,
                slot = options.Slot,
                durationSeconds = options.DurationSeconds > 0 ? options.DurationSeconds : (double?)null,
            }), CallTimeout, token);

            var activity = StatusActivity.Build(options, _started);
            if (activity is null)
            {
                await _context.Bus.CallAsync(Presence, "app.clear", HubPayload.Json(new { }), CallTimeout, token);
                Show(UiLevel.Warning, Loc.T("Напиши хотя бы одну строку статуса в настройках", "Write at least one status line in the settings"));
                return;
            }

            await _context.Bus.CallAsync(Presence, "app.update", HubPayload.Json(new JsonObject { ["activity"] = activity }), CallTimeout, token);
            Show(UiLevel.Ok, Loc.T("Передан в Discord. Очередь и соединение видны в плагине Discord, вкладка «Приложения»",
                "Handed to Discord. The queue and the connection are on the Apps tab of the Discord plugin"));
        }
        catch (HubCallException ex)
        {
            Show(UiLevel.Error, ex.Message);
            if (ex.Status != StatusCode.InvalidArgument) _context.Logger.Warning(ex.Message);
        }
        catch (OperationCanceledException)
        {
            // Плагин останавливается.
        }
        finally
        {
            _sync.Release();
        }
    }

    private void Show(string level, string status) => _context.Ui.SetStatus("status", level, status);

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        yield return Ui.Page("main", "Discord Status", "E8BD",
            Ui.Status("status"),
            Ui.Text(Loc.T(
                "Текст, картинки и позиция задаются на вкладке «Настройки». Включить, выключить и поставить своё время показа можно и в плагине Discord, если там несколько аппов.",
                "Text, images and slot are set on the Settings tab. You can also turn it on and off and set its own time in the Discord plugin when there are several apps."),
                "caption"));
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
    }
}
