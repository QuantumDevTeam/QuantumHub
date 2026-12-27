using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Sound;

/// <summary>
/// Библиотека звуков для остальных плагинов. Сама ничего не слушает: проигрывает то, о чём попросят,
/// из файла или из данных в памяти, и умеет пищать системным динамиком. Играет и сводит звуки Audio Devices.
/// </summary>
[HubPlugin]
public sealed class SoundPlugin : IHubPlugin, IDependencyAware, IUiProvider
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

    private const string AudioDevices = "cap:audio.devices";

    private readonly SemaphoreSlim _gainGate = new(1, 1);
    private IPluginContext _context = null!;
    private SoundSourceRegistry _sources = null!;
    private string? _lastSource;

    // #<UNRV>
    private const string FileRow = "file";
    /// <summary>Файл, выбранный на странице для проверки, и его звук.</summary>
    private string? _testFile;
    private string? _testId;

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _sources = new SoundSourceRegistry()
            .Add(new FileSoundSourceProvider(context.Paths.DataDir))
            .Add(new DataSoundSourceProvider());
        context.Config.Changed += OnConfigChanged;
        await SendMasterGainAsync(token);

        context.Bus.Handle(PlayMethod, HandlePlayAsync);
        context.Bus.Handle(StopMethod, HandleStopAsync);
        context.Bus.Handle(BeepMethod, HandleBeepAsync);
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        _context.Config.Changed -= OnConfigChanged;
        try
        {
            await _context.Bus.CallAsync(AudioDevices, "playback.stop", token: token);
        }
        catch (HubCallException)
        {
            // Audio Devices уже остановлен, а с ним и звуки.
        }
    }

    // #<UNRV>
    /// <summary>Audio Devices хранит громкость в памяти и после перезапуска её не помнит.</summary>
    public Task OnDependencyRestartedAsync(string providerId, CancellationToken token) => SendMasterGainAsync(token);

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
        var id = await PlayAsync(source, volume / 100, play.Loop, token);
        return HubPayload.Json(new PlaySoundResponse(id, source.Name, true, null));
    }

    // #<UNRV>
    /// <summary>Чужой или уже закончившийся id — не ошибка: останавливать нечего.</summary>
    private async ValueTask<HubPayload> HandleStopAsync(HubRequest request, CancellationToken token)
    {
        var stop = request.Payload.IsEmpty ? null : request.Payload.AsJson<StopSoundRequest>();
        await _context.Bus.CallAsync(AudioDevices, "playback.stop", HubPayload.Json(new { id = stop?.Id }), token: token);
        return HubPayload.Empty;
    }

    // #<UNRV>
    /// <summary>Просит Audio Devices проиграть звук и возвращает его id.</summary>
    private async Task<string> PlayAsync(SoundSource source, double gain, bool loop, CancellationToken token)
    {
        var answer = await _context.Bus.CallAsync(AudioDevices, "playback.play",
            HubPayload.Json(new { path = source.Path, dataBase64 = source.DataBase64, gain, loop }), token: token);
        _lastSource = source.Name;
        _context.Ui.Set("last", source.Name);
        return answer.AsJson<PlaybackStarted>()!.Id;
    }

    private async ValueTask<HubPayload> HandleBeepAsync(HubRequest request, CancellationToken token)
    {
        var beep = request.Payload.IsEmpty
            ? new BeepRequest()
            : request.Payload.AsJson<BeepRequest>() ?? new BeepRequest();
        Validate(beep);

        if (_context.Config.Get(EnabledSetting, true))
        {
            await SystemBeep.PlayAsync(beep.Frequency, beep.DurationMs, token);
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
        if (key == VolumeSetting) _ = ApplyVolumeAsync();
    }

    // #<UNRV>
    private async Task ApplyVolumeAsync()
    {
        try
        {
            await SendMasterGainAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _context.Logger.Warning(Loc.T($"Не удалось сменить громкость: {ex.Message}", $"Could not change the volume: {ex.Message}"));
        }
    }

    // #<UNRV>
    /// <summary>По одному, и настройка читается перед самой отправкой: ползунок меняет её часто, а остаться должно последнее.</summary>
    private async Task SendMasterGainAsync(CancellationToken token)
    {
        await _gainGate.WaitAsync(token);
        try
        {
            await _context.Bus.CallAsync(AudioDevices, "playback.gain", HubPayload.Json(new { gain = MasterGain() }), token: token);
        }
        finally
        {
            _gainGate.Release();
        }
    }

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        _context.Ui.Set("last", _lastSource ?? Loc.T("пока ничего", "nothing yet"));
        ShowFile();
        yield return Ui.Page("main", 
            Loc.T("Звук", "Sound"), "E767",
            Ui.Text(Loc.T(
                "Другие плагины проигрывают звуки через возможность audio.sound. Громкость настраивается на вкладке настроек.",
                "Other plugins play sounds through the audio.sound capability. Volume is configured on the settings tab.")),
            Ui.Row(
                Ui.Button("beep", Loc.T("Проверить бип", "Test beep"), accent: true),
                Ui.Button("tone", Loc.T("Проверить звук", "Test sound"))),
            // #<UNRV>
            Ui.Status(FileRow,
                Ui.FilePicker("file.pick", Loc.T("Выбрать файл…", "Choose a file…"), ".mp3", ".wav", ".flac", ".m4a", ".aac", ".wma"),
                Ui.Button("file.play", Loc.T("Играть", "Play")),
                Ui.Button("file.stop", Loc.T("Стоп", "Stop"))),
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
            // #<UNRV>
            case "file.pick" when uiEvent.Value.Length > 0:
                _testFile = uiEvent.Value;
                ShowFile();
                _ = TestFileAsync();
                break;
            case "file.play":
                _ = TestFileAsync();
                break;
            case "file.stop":
                _ = StopFileAsync();
                break;
        }
    }

    private async Task TestBeepAsync()
    {
        try
        {
            if (!_context.Config.Get(EnabledSetting, true)) return;
            await SystemBeep.PlayAsync(880, 200, CancellationToken.None);
            _context.Ui.Set("last", Loc.T("бип 880 Гц", "beep 880 Hz"));
        }
        catch (Exception ex)
        {
            _context.Logger.Warning(Loc.T($"Не удалось пискнуть: {ex.Message}", $"Could not beep: {ex.Message}"));
        }
    }

    // #<UNRV>
    private void ShowFile(string? error = null)
    {
        if (error is not null)
            _context.Ui.SetStatus(FileRow, UiLevel.Error, Loc.T("Файл не играет", "The file does not play"), error);
        else if (_testFile is { } path)
            _context.Ui.SetStatus(FileRow, UiLevel.Ok, Path.GetFileName(path));
        else
            _context.Ui.SetStatus(FileRow, UiLevel.Off, Loc.T("Свой файл", "Your own file"), Loc.T("Можно менять наушники, пока он играет.", "You can switch headphones while it plays."));
    }

    // #<UNRV>
    /// <summary>Играет выбранный файл с начала.</summary>
    private async Task TestFileAsync()
    {
        if (_testFile is not { } path || !_context.Config.Get(EnabledSetting, true)) return;
        try
        {
            await StopFileAsync();
            var source = await _sources.CreateAsync(new SoundSourceSpec("file", path), CancellationToken.None);
            _testId = await PlayAsync(source, gain: 1, loop: false, CancellationToken.None);
            ShowFile();
        }
        catch (Exception ex)
        {
            ShowFile(ex.Message);
        }
    }

    // #<UNRV>
    private async Task StopFileAsync()
    {
        if (_testId is not { } id) return;
        _testId = null;
        try
        {
            await _context.Bus.CallAsync(AudioDevices, "playback.stop", HubPayload.Json(new { id }));
        }
        catch (HubCallException)
        {
            // Доиграл сам.
        }
    }

    private async Task TestToneAsync()
    {
        try
        {
            if (!_context.Config.Get(EnabledSetting, true)) return;
            var tone = Convert.ToBase64String(WavAudio.Tone(660, 600));
            var source = new SoundSource(Loc.T("проверочный сигнал", "test tone"), DataBase64: tone);
            await PlayAsync(source, gain: 1, loop: false, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _context.Logger.Warning(Loc.T($"Не удалось проиграть звук: {ex.Message}",
                $"Could not play the sound: {ex.Message}"));
        }
    }
}
