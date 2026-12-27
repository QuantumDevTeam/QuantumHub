using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Sound;

/// <summary>
/// Библиотека звуков для остальных плагинов. Сама ничего не слушает: проигрывает то, о чём попросят,
/// из файла или из данных в памяти, сводит несколько звуков сразу и умеет пищать системным динамиком.
/// </summary>
[HubPlugin]
public sealed class SoundPlugin : IHubPlugin, IUiProvider
{
    /// <summary>Возможность, которую предоставляет плагин: <c>cap:audio.sound</c>.</summary>
    public const string Capability = "audio.sound";

    /// <summary>Проиграть звук. Тело: <see cref="PlaySoundRequest"/> в JSON.</summary>
    public const string PlayMethod = "sound.play";

    /// <summary>Остановить звук. Тело: <see cref="StopSoundRequest"/> в JSON, можно пусто.</summary>
    public const string StopMethod = "sound.stop";

    /// <summary>Пискнуть системным динамиком. Тело: <see cref="BeepRequest"/> в JSON, можно пусто.</summary>
    public const string BeepMethod = "sound.beep";

    /// <summary>Ключ настройки общей громкости в процентах.</summary>
    public const string VolumeSetting = "volume";

    /// <summary>Ключ настройки «проигрывать звуки».</summary>
    public const string EnabledSetting = "enabled";

    private readonly Lock _gate = new();
    private readonly IAudioOutput _output = new NaudioAudioOutput();
    private readonly Dictionary<string, IPlayback> _playing = new(StringComparer.Ordinal);
    private IPluginContext _context = null!;
    private SoundSourceRegistry _sources = null!;
    private string? _lastSource;

    /// <inheritdoc/>
    public Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _sources = new SoundSourceRegistry()
            .Add(new FileSoundSourceProvider(context.Paths.DataDir))
            .Add(new DataSoundSourceProvider());
        _output.MasterGain = MasterGain();
        context.Config.Changed += OnConfigChanged;

        context.Bus.Handle(PlayMethod, HandlePlayAsync);
        context.Bus.Handle(StopMethod, HandleStopAsync);
        context.Bus.Handle(BeepMethod, HandleBeepAsync);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken token)
    {
        _context.Config.Changed -= OnConfigChanged;
        lock (_gate) _playing.Clear();
        _output.Dispose();
        return Task.CompletedTask;
    }

    private async ValueTask<HubPayload> HandlePlayAsync(HubRequest request, CancellationToken token)
    {
        var play = request.Payload.AsJson<PlaySoundRequest>()
                   ?? throw new HubCallException(StatusCode.InvalidArgument,
                       Loc.T("Пустой запрос звука.", "Empty sound request."));

        // Источник проверяется всегда: неверный путь лучше увидеть и при выключенном звуке.
        var source = await _sources.CreateAsync(play.Source, token);

        if (!_context.Config.Get(EnabledSetting, true))
            return HubPayload.Json(new PlaySoundResponse(null, source.Name, false,
                Loc.T("Звуки выключены в настройках плагина Sound.",
                    "Sounds are turned off in the Sound plugin settings.")));

        if (play.Volume is { } requested && !double.IsFinite(requested))
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T("Громкость звука должна быть числом.", "The sound volume must be a number."));

        var volume = Math.Clamp(play.Volume ?? 100d, 0, 100d);
        var playback = await _output.PlayAsync(source, new PlaybackSettings(volume / 100, play.Loop), token);
        Remember(playback, source.Name);
        return HubPayload.Json(new PlaySoundResponse(playback.Id, source.Name, true, null));
    }

    private ValueTask<HubPayload> HandleStopAsync(HubRequest request, CancellationToken token)
    {
        var stop = request.Payload.IsEmpty
            ? new StopSoundRequest()
            : request.Payload.AsJson<StopSoundRequest>() ?? new StopSoundRequest();

        if (string.IsNullOrEmpty(stop.Id))
        {
            lock (_gate) _playing.Clear();
            _output.StopAll();
            return ValueTask.FromResult(HubPayload.Empty);
        }

        IPlayback? playback;
        lock (_gate)
        {
            PruneFinished();
            _playing.Remove(stop.Id, out playback);
        }

        // Чужой или уже закончившийся id — не ошибка: останавливать нечего.
        playback?.Stop();
        return ValueTask.FromResult(HubPayload.Empty);
    }

    private async ValueTask<HubPayload> HandleBeepAsync(HubRequest request, CancellationToken token)
    {
        var beep = request.Payload.IsEmpty
            ? new BeepRequest()
            : request.Payload.AsJson<BeepRequest>() ?? new BeepRequest();
        Validate(beep);

        if (_context.Config.Get(EnabledSetting, true))
        {
            await _output.BeepAsync(new BeepSettings(beep.Frequency, beep.DurationMs), token);
            _context.Ui.Set("last", Loc.T($"бип {beep.Frequency} Гц", $"beep {beep.Frequency} Hz"));
        }

        return HubPayload.Empty;
    }

    /// <summary>Те же пределы, что у <see cref="Console.Beep(int, int)"/>: иначе он бросит исключение.</summary>
    private static void Validate(BeepRequest beep)
    {
        if (beep.Frequency is < 37 or > 32767)
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T("Частота бипа — от 37 до 32767 Гц.", "The beep frequency must be from 37 to 32767 Hz."));

        if (beep.DurationMs is < 1 or > 10000)
            throw new HubCallException(StatusCode.InvalidArgument,
                Loc.T("Длительность бипа — от 1 до 10000 мс.", "The beep duration must be from 1 to 10000 ms."));
    }

    private double MasterGain()
    {
        var volume = _context.Config.Get(VolumeSetting, 100d);
        return double.IsFinite(volume) ? Math.Clamp(volume, 0, 100) / 100 : 1;
    }

    private void OnConfigChanged(string key)
    {
        if (key == VolumeSetting) _output.MasterGain = MasterGain();
    }

    private void Remember(IPlayback playback, string source)
    {
        lock (_gate)
        {
            PruneFinished();
            _playing[playback.Id] = playback;
            _lastSource = source;
        }

        _context.Ui.Set("last", source);
    }

    /// <summary>Убирает из словаря звуки, которые уже доиграли. Вызывается под <see cref="_gate"/>.</summary>
    private void PruneFinished()
    {
        foreach (var id in _playing.Where(pair => !pair.Value.IsPlaying).Select(pair => pair.Key).ToList())
            _playing.Remove(id);
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        lock (_gate) PruneFinished();
        _context.Ui.Set("last", _lastSource ?? Loc.T("пока ничего", "nothing yet"));
        yield return Ui.Page("main", 
            Loc.T("Звук", "Sound"), "E767",
            Ui.Text(Loc.T(
                "Другие плагины проигрывают звуки через возможность audio.sound. Громкость настраивается на вкладке настроек.",
                "Other plugins play sounds through the audio.sound capability. Volume is configured on the settings tab.")),
            Ui.Row(
                Ui.Button("beep", Loc.T("Проверить бип", "Test beep"), accent: true),
                Ui.Button("tone", Loc.T("Проверить звук", "Test sound"))),
            Ui.KeyValue(Loc.T("Последний звук", "Last sound"), "last")
            );
    }

    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        switch (uiEvent.NodeId)
        {
            case "beep":
                _ = TestBeepAsync();
                break;
            case "tone":
                _ = TestToneAsync();
                break;
        }
    }

    private async Task TestBeepAsync()
    {
        try
        {
            if (!_context.Config.Get(EnabledSetting, true)) return;
            await _output.BeepAsync(new BeepSettings(880, 200), CancellationToken.None);
            _context.Ui.Set("last", Loc.T("бип 880 Гц", "beep 880 Hz"));
        }
        catch (Exception ex)
        {
            _context.Logger.Warning(Loc.T($"Не удалось пискнуть: {ex.Message}", $"Could not beep: {ex.Message}"));
        }
    }

    private async Task TestToneAsync()
    {
        try
        {
            if (!_context.Config.Get(EnabledSetting, true)) return;
            var source = new DataSoundSource(WavAudio.Tone(660, 600));
            var playback = await _output.PlayAsync(source, new PlaybackSettings(Gain: 1, Loop: false),
                CancellationToken.None);
            Remember(playback, source.Name);
        }
        catch (Exception ex)
        {
            _context.Logger.Warning(Loc.T($"Не удалось проиграть звук: {ex.Message}",
                $"Could not play the sound: {ex.Message}"));
        }
    }
}
