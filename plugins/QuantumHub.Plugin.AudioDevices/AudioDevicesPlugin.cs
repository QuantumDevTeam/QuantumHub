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
    private const int PageRefreshMs = 300;
    /// <summary>Id строки с громкостью системы. Двоеточия в имени процесса не бывает.</summary>
    private const string SystemRow = "system:";

    private readonly WasapiAudioDevices _audio = new();
    private readonly PlaybackService _playback = new();
    private readonly Lock _gate = new();
    private IPluginContext _context = null!;
    private MicMeterPool _meters = null!;
    private AudioCurrent? _last;
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private MasterVolume _volume = null!;
    /// <summary>Открыта ли страница плагина. Пока нет, читать приложения и устройства для неё незачем.</summary>
    private volatile bool _pageOpen;

    // #<UNRV>
    /// <summary>Событие: поменялась громкость ПК. Тело как у volume.get.</summary>
    public const string VolumeTopic = "audio.volume.changed";
    private static readonly TimeSpan VolumeDelay = TimeSpan.FromMilliseconds(100);
    private int _volumePending;

    /// <inheritdoc/>
    public Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _volume = new MasterVolume();
        _volume.Changed += OnVolumeChanged;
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
        // #<UNRV>
        context.Bus.Handle("volume.set", (request, _) =>
        {
            if (request.Payload.AsJson<SetVolumeRequest>() is not { } change || (change.Level is null && change.Muted is null))
                throw new HubCallException(StatusCode.InvalidArgument, Loc.T("Нужны level или muted.", "level or muted is required."));

            if (change.Level is { } level) _volume.Set(level);
            if (change.Muted is { } muted) _volume.Mute(muted);
            return ValueTask.FromResult(HubPayload.Json(_volume.Current));
        });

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
    
    // #<UNRV>
    /// <summary>Громкость системы и приложения со звуком.</summary>
    private void ShowSound()
    {
        var volume = _volume.Current;
        List<UiItem> system = volume.Available
            ? [new UiItem(SystemRow, Loc.T("Система", "System"))
            {
                Icon = volume.Muted ? "E74F" : "E767",
                Value = Math.Round(volume.Level * 100),
                Badge = volume.Muted ? Loc.T("без звука", "muted") : null,
            }]
            : [];
        // По имени, а не по громкости: иначе строки прыгали бы под рукой.
        var apps = _audio.Sessions().OrderBy(session => session.Process, StringComparer.OrdinalIgnoreCase).Select(session => new UiItem(session.Process, session.Process)
        {
            Icon = session.Muted ? "E74F" : "E767",
            Level = Math.Round(session.Peak, 2),
            Value = Math.Round(session.Volume * 100),
            Badge = session.Muted ? Loc.T("без звука", "muted") : null,
        });
        _context.Ui.SetItems("volumes", system.Concat(apps));
    }

    // #<UNRV>
    /// <summary>Списки устройств с отметкой на нынешних.</summary>
    private void ShowDevices()
    {
        var all = _audio.List();
        var current = _audio.Current();
        _context.Ui.SetItems("playback", all.Playback.Select(device => Row(device, "E7F5", current.Playback)));
        _context.Ui.SetItems("recording", all.Recording.Select(device => Row(device, "E720", current.Recording)));

        static UiItem Row(AudioDevice device, string icon, AudioDevice? current) =>
            new(device.Id, device.Name) { Icon = icon, Selected = device.Id == current?.Id, Clickable = true };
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
                    if (_pageOpen) ShowDevices();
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

    // #<UNRV>
    /// <summary>Ползунок в Windows сообщает о каждом шаге. Наружу уходит одно событие на все, что случились за <see cref="VolumeDelay"/>.</summary>
    private void OnVolumeChanged()
    {
        if (Interlocked.Exchange(ref _volumePending, 1) == 0) _ = PublishVolumeAsync();
    }

    // #<UNRV>
    private async Task PublishVolumeAsync()
    {
        await Task.Delay(VolumeDelay);
        Interlocked.Exchange(ref _volumePending, 0);
        await _context.Bus.PublishAsync(VolumeTopic, HubPayload.Json(_volume.Current));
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
        if (_pageOpen) ShowDevices();
        _ = _context.Bus.PublishAsync(ChangedTopic, HubPayload.Json(current));
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        ShowDevices();
        ShowSound();

        yield return Ui.Page("main", Loc.T("Устройства", "Devices"), "E767",
            Ui.Text(Loc.T("Громкость", "Volume"), "subtitle"),
            Ui.Items("volumes", "volumes", Loc.T("Нет устройства вывода", "No output device")),
            Ui.Text(Loc.T("Наушники и динамики", "Headphones and speakers"), "subtitle"),
            Ui.Items("playback", "playback", Loc.T("Устройств нет", "No devices")),
            Ui.Text(Loc.T("Микрофоны", "Microphones"), "subtitle"),
            Ui.Items("recording", "recording", Loc.T("Микрофонов нет", "No microphones")),
            Ui.Text(Loc.T("Щелчок по устройству делает его устройством по умолчанию.", "Click a device to make it the default one."), "caption"),
            Ui.Live("live", PageRefreshMs));
    }

    // #<UNRV>
    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        switch (uiEvent.NodeId)
        {
            case "live":
                _pageOpen = uiEvent.Event != "closed";
                if (_pageOpen) ShowSound();
                break;
            case "playback" or "recording" when uiEvent.Event == "click":
                _audio.SetDefault(uiEvent.Value);
                CheckForChange();
                break;
            case "volumes" when UiItemValue.Parse(uiEvent.Value) is { } change:
                if (change.Id == SystemRow) _volume.Set(change.Value / 100);
                else _audio.SetSessionVolume(change.Id, change.Value / 100);
                break;
        }
    }
}
