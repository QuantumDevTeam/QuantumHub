using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.AudioDevices;

/// <summary>
/// Отдаёт звуковые устройства и воспроизведение наружу как возможность audio.devices. Смену устройства замечает, кто бы её
/// ни сделал: плагин, другая программа или сам пользователь.
/// </summary>
[HubPlugin]
public sealed class AudioDevicesPlugin : IHubPlugin, IUiProvider
{
    /// <summary>Топик смены устройства по умолчанию. Тело: <see cref="AudioCurrent"/> в JSON.</summary>
    public const string ChangedTopic = "audio.default.changed";

    private const int FadeStepMs = 20;

    private readonly WasapiAudioDevices _audio = new();
    private readonly PlaybackService _playback = new();
    private readonly Lock _gate = new();
    private IPluginContext _context = null!;
    private MicMeterPool _meters = null!;
    private AudioCurrent? _last;
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private MasterVolume _volume = null!;

    /// <inheritdoc/>
    public Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _volume = new MasterVolume();
        _meters = new MicMeterPool(id => new WasapiMicMeter(id), TimeProvider.System, context.Logger.Warning);
        context.Bus.Handle("devices.list", (_, _) => ValueTask.FromResult(HubPayload.Json(_audio.List())));
        context.Bus.Handle("devices.current", (_, _) => ValueTask.FromResult(HubPayload.Json(_audio.Current())));
        context.Bus.Handle("devices.set", (request, _) =>
        {
            var id = request.Payload.AsJson<SetDefaultRequest>()?.Id;
            if (string.IsNullOrEmpty(id)) throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Нужен id устройства.", "A device id is required."));

            _audio.SetDefault(id);
            CheckForChange();
            return ValueTask.FromResult(HubPayload.Empty);
        });

        context.Bus.Handle("sessions.list", (_, _) => ValueTask.FromResult(HubPayload.Json(_audio.Sessions())));
        context.Bus.Handle("sessions.volume", async (request, token) =>
        {
            var change = request.Payload.AsJson<SetSessionVolumeRequest>();
            if (string.IsNullOrEmpty(change?.Process)) throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Нужно имя процесса.", "A process name is required."));

            await FadeAsync(change, token);
            return HubPayload.Empty;
        });
        
        context.Bus.Handle("volume.get", (_, _) =>
            ValueTask.FromResult(HubPayload.Json(_volume.Current)));
        ShowVolume();

        context.Bus.Handle("mics.levels", (request, _) =>
        {
            var ids = request.Payload.IsEmpty ? null : request.Payload.AsJson<MicLevelsRequest>()?.Ids;
            return ValueTask.FromResult(HubPayload.Json(MicLevels(ids ?? [])));
        });

        _playback.Register(context.Bus);

        CheckForChange();
        _stop = new CancellationTokenSource();
        _loop = Task.Run(() => WatchAsync(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        if (_stop is not null) await _stop.CancelAsync();
        if (_loop is not null) await _loop;
        _playback.Dispose();
        _meters.Dispose();
        _volume.Dispose();
    }
    
    private void ShowVolume()
    {
        var volume = _volume.Current;
        _context.Ui.Set("volume", !volume.Available
            ? Loc.T("нет устройства", "no device")
            : Loc.T($"{volume.Level:P0}{(volume.Muted ? " (выключен)" : string.Empty)}",
                $"{volume.Level:P0}{(volume.Muted ? " (muted)" : string.Empty)}"));
    }

    /// <summary>Спрашивает только про то, что правда есть: мусорный id не должен превращаться в попытки открыть устройство.</summary>
    private List<MicLevel> MicLevels(IReadOnlyList<string> ids)
    {
        var mics = _audio.Mics();
        var peaks = _meters.Read(mics.Select(mic => mic.Id).Where(ids.Contains));
        return mics.Select(mic => peaks.TryGetValue(mic.Id, out var peak) ? mic with { Peak = peak, Listening = true } : mic).ToList();
    }

    private async Task FadeAsync(SetSessionVolumeRequest change, CancellationToken token)
    {
        var start = _audio.Sessions().FirstOrDefault(session => session.Process.Equals(change.Process, StringComparison.OrdinalIgnoreCase));
        var steps = start is null ? 1 : Math.Max(1, change.FadeMs / FadeStepMs);
        for (var i = 1; i <= steps; i++)
        {
            var volume = start is null ? change.Volume : start.Volume + (change.Volume - start.Volume) * i / steps;
            _audio.SetSessionVolume(change.Process, volume);
            if (i < steps) await Task.Delay(FadeStepMs, token);
        }
    }

    private async Task WatchAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(_context.Config.Get("checkSeconds", 2d)), token);
                try
                {
                    _meters.Expire();
                    CheckForChange();
                    if (!_volume.Current.Available) _volume.Rebind();
                    ShowVolume();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _context.Logger.Warning(Loc.T($"Не удалось прочитать устройства: {ex.Message}", $"Could not read the devices: {ex.Message}"));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Плагин останавливается.
        }
    }

    private void CheckForChange()
    {
        var current = _audio.Current();
        lock (_gate)
        {
            if (current == _last) return;
            _last = current;
        }

        // Громкость принадлежит устройству: после его смены подписка переезжает на новое.
        _volume.Rebind();
        _context.Ui.Set("playback", current.Playback?.Name ?? Loc.T("нет", "none"));
        _context.Ui.Set("recording", current.Recording?.Name ?? Loc.T("нет", "none"));
        _ = _context.Bus.PublishAsync(ChangedTopic, HubPayload.Json(current));
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        var all = _audio.List();
        _context.Ui.Set("playbackDevices", string.Join('\n', all.Playback.Select(device => device.Name)));
        _context.Ui.Set("recordingDevices", string.Join('\n', all.Recording.Select(device => device.Name)));
        _context.Ui.Set("sessions", string.Join('\n', _audio.Sessions().OrderByDescending(session => session.Peak)
            .Select(session => Loc.T($"{session.Process}: громкость {session.Volume:P0}, уровень {session.Peak:0.00}", $"{session.Process}: volume {session.Volume:P0}, level {session.Peak:0.00}"))));

        yield return Ui.Page("main", Loc.T("Устройства", "Devices"), "E767",
            Ui.KeyValue(Loc.T("Наушники сейчас", "Current output"), "playback"),
            Ui.KeyValue(Loc.T("Микрофон сейчас", "Current microphone"), "recording"),
            Ui.KeyValue(Loc.T("Громкость системы", "System volume"), "volume"),
            Ui.Text(Loc.T("Наушники и динамики", "Headphones and speakers"), "subtitle"),
            Ui.BoundText("playbackDevices", "mono"),
            Ui.Text(Loc.T("Микрофоны", "Microphones"), "subtitle"),
            Ui.BoundText("recordingDevices", "mono"),
            Ui.Text(Loc.T("Приложения со звуком, на момент открытия", "Apps playing sound, when opened"), "subtitle"),
            Ui.BoundText("sessions", "mono"));
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
    }
}
