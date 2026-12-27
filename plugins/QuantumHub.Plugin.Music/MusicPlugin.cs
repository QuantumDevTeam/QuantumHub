using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Music;

/// <summary>Текущий трек. Ответ player.current и тело события media.player.changed.</summary>
/// <param name="Title">Название.</param>
/// <param name="Artist">Исполнитель.</param>
/// <param name="Album">Альбом.</param>
/// <param name="App">Приложение.</param>
/// <param name="State">"playing", "paused" или "stopped".</param>
/// <param name="PositionSec">Текущая позиция.</param>
/// <param name="DurationSec">Длительность.</param>
/// <param name="HasThumbnail">Есть ли обложка, её отдаёт player.thumbnail.</param>
/// <param name="Cover">Имя обложки: у другой картинки оно другое.</param>
public sealed record TrackInfo(
    string Title,
    string Artist,
    string Album,
    string App,
    string State,
    double PositionSec,
    double DurationSec,
    bool HasThumbnail,
    string? Cover);

/// <summary>
/// Показывает трек и приглушает музыку. Здесь только связь с хабом: что считать событием, решает
/// <see cref="MusicTracker"/>, а громкостью управляет <see cref="DuckEngine"/>.
/// </summary>
[HubPlugin]
public sealed class MusicPlugin : IHubPlugin, IUiProvider
{
    /// <summary>Топик смены трека или состояния. Тело: <see cref="TrackInfo"/> в JSON, либо пусто, если плеера нет.</summary>
    public const string ChangedTopic = "media.player.changed";

    private const string NotificationKey = "music";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan DuckInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>Пауза после сигнала: при смене трека система присылает пачку событий, и данные в них собираются не сразу.</summary>
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(350);

    private readonly MusicTracker _tracker = new();
    private readonly SmtcMediaSource _source = new();
    private readonly SemaphoreSlim _changed = new(0);
    private IPluginContext _context = null!;
    private DuckEngine _duck = null!;
    private TrackCover _cover = null!;
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private Task? _duckLoop;

    /// <inheritdoc/>
    public async Task StartAsync(IPluginContext context, CancellationToken token)
    {
        _context = context;
        _duck = new DuckEngine(new BusAudioSessions(context.Bus), new ConfigDuckMemory(context.Config), ReadDuckOptions);

        _cover = new TrackCover(_source.ReadThumbnailAsync, OnSourceChanged, TimeProvider.System);

        context.Bus.Handle("player.current", (_, _) => ValueTask.FromResult(HubPayload.Json(CurrentTrack())));
        context.Bus.Handle("player.thumbnail", (_, _) => ValueTask.FromResult(_cover.Image is { } image ? HubPayload.Bytes(image) : HubPayload.Empty));

        context.Bus.Handle("player.control", async (request, _) =>
        {
            await ControlAsync(request.Payload.AsText());
            return HubPayload.Empty;
        });

        _source.Changed += OnSourceChanged;
        await _source.StartAsync();

        // Хаб мог упасть, пока музыка была приглушена.
        await TryAsync(_duck.ReleaseAsync);

        _stop = new CancellationTokenSource();
        _loop = Task.Run(() => TrackLoopAsync(_stop.Token), CancellationToken.None);
        _duckLoop = Task.Run(() => DuckLoopAsync(_stop.Token), CancellationToken.None);
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken token)
    {
        _source.Changed -= OnSourceChanged;
        if (_stop is not null) await _stop.CancelAsync();
        if (_loop is not null) await _loop;
        if (_duckLoop is not null) await _duckLoop;
        await TryAsync(_duck.ReleaseAsync);
        _source.Dispose();
    }

    // #<UNRV>
    /// <summary>Управляет плеером, чей трек сейчас показан.</summary>
    /// <param name="command">"toggle", "next" или "previous".</param>
    private async Task ControlAsync(string command)
    {
        if (_tracker.Current is not { } track) throw new HubCallException(StatusCode.FailedPrecondition, Loc.T("Плеер не найден.", "No player found."));
        if (!await _source.ControlAsync(track.AppId, command)) throw new HubCallException(StatusCode.FailedPrecondition, Loc.T("Плеер не принял команду.", "The player did not accept the command."));
        OnSourceChanged();
    }

    private void OnSourceChanged()
    {
        if (_changed.CurrentCount == 0) _changed.Release();
    }

    private async Task TrackLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                // Система сообщает не обо всём, поэтому кроме событий есть и обычная проверка.
                if (await _changed.WaitAsync(PollInterval, token)) await Task.Delay(SettleDelay, token);
                await TryAsync(RefreshAsync);
            }
        }
        catch (OperationCanceledException)
        {
            // Плагин останавливается.
        }
    }

    private async Task DuckLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(DuckInterval, token);
                if (_context.Config.Get("ducking", true) || _duck.IsDucked)
                    await TryAsync(() => _duck.TickAsync(_tracker.Current?.State == PlaybackState.Playing));

                ShowDuck();
            }
        }
        catch (OperationCanceledException)
        {
            // Плагин останавливается.
        }
    }

    /// <summary>Без зависимости audio.devices приглушения просто нет: всё остальное продолжает работать.</summary>
    private async Task TryAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is HubCallException or System.Runtime.InteropServices.COMException)
        {
            _context.Logger.Debug(ex.Message);
        }
    }

    private async Task RefreshAsync()
    {
        var previous = _tracker.Current;
        var sessions = await _source.ReadAsync();
        var apps = List("musicApps");
        var change = _tracker.Update(sessions, apps, DateTimeOffset.UtcNow);
        var current = _tracker.Current;

        var coverArrived = await _cover.UpdateAsync(current);

        PushState();
        ShowPlayers(sessions);
        if (change != MusicChange.None || current?.State != previous?.State || _tracker.Seeked || coverArrived)
            _ = _context.Bus.PublishAsync(ChangedTopic, CurrentTrack() is { } track ? HubPayload.Json(track) : HubPayload.Empty);

        if (change is not (MusicChange.None or MusicChange.Stopped) && current is not null) await NotifyAsync(current, change);
        else if (coverArrived) await ShowCoverAsync();
    }

    // #<UNRV>
    /// <summary>Обложка пришла позже названия: она появляется в том же окошке, а если его уже нет, ничего не происходит.</summary>
    private async Task ShowCoverAsync()
    {
        if (_cover.Image is { } image)
            await _context.Bus.CallAsync("cap:ui.notifications", "notify.image", HubPayload.Json(new { key = NotificationKey, imageBase64 = Convert.ToBase64String(image) }));
    }

    private async Task NotifyAsync(MediaSession track, MusicChange change)
    {
        var config = _context.Config;
        var wanted = change is MusicChange.Paused or MusicChange.Resumed ? config.Get("notifyPause", true) : config.Get("notifications", true);
        if (!wanted) return;

        var album = config.Get("showAlbum", true) ? track.Album : string.Empty;
        var details = string.Join(" · ", new[] { track.Artist, album }.Where(part => part.Length > 0));
        await _context.Bus.CallAsync("cap:ui.notifications", "notify.show", HubPayload.Json(new
        {
            key = NotificationKey,
            title = track.Title,
            subtitle = details,
            imageBase64 = _cover.Image is { } image ? Convert.ToBase64String(image) : null,
            imagePending = _cover.IsPending,
            badge = change == MusicChange.Paused ? "pause" : null,
            capture = config.Get("noticeCapture", CaptureGuard.WithObs),
        }));
    }

    private TrackInfo? CurrentTrack()
    {
        if (_tracker.Current is not { } track) return null;

        return new TrackInfo(track.Title, track.Artist, track.Album, track.AppId, track.State.ToString().ToLowerInvariant(),
            track.PositionAt(DateTimeOffset.UtcNow), track.DurationSec, _cover.Image is not null, _cover.Id);
    }

    private DuckOptions ReadDuckOptions()
    {
        var config = _context.Config;
        return new DuckOptions(
            config.Get("ducking", true),
            config.Get("duckMode", "whitelist") == "blacklist",
            List("duckApps"),
            List("duckIgnore"),
            List("musicApps"),
            config.Get("duckVolume", 15d) / 100,
            (int)config.Get("duckFadeMs", 150d),
            config.Get("duckThreshold", 1d) / 100,
            ReleaseTicks: (int)Math.Ceiling(config.Get("duckReleaseSeconds", 3d) / DuckInterval.TotalSeconds));
    }

    private List<string> List(string key) => _context.Config.Get(key, new List<string>())!;

    // #<UNRV>
    private void PushState()
    {
        var track = _tracker.Current;
        var ui = _context.Ui;
        ui.Set("track.title", track?.Title ?? Loc.T("Музыка не играет", "No music playing"));
        ui.Set("track.subtitle", track?.Artist ?? Loc.T("Включи её в приложении из настройки «Музыкальные приложения».", "Start it in an app from the \"Music apps\" setting."));
        ui.Set("track.detail", track is null ? string.Empty : string.Join(" · ", new[] { track.Album, track.AppId }.Where(part => part.Length > 0)));
        ui.Set("track.state", track is null ? string.Empty : track.State.ToString().ToLowerInvariant());
        ui.Set("track.duration", Seconds(track?.DurationSec ?? 0));
        ui.Set("track.position", Seconds(track?.PositionAt(DateTimeOffset.UtcNow) ?? 0));
        ui.Set("track.cover", _cover.Id ?? string.Empty);

        static string Seconds(double value) => value.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
    }

    // #<UNRV>
    private void ShowDuck()
    {
        if (!_context.Config.Get("ducking", true)) _context.Ui.SetStatus("duck", UiLevel.Off, Loc.T("Приглушение выключено", "Ducking is off"));
        else if (_duck.IsDucked) _context.Ui.SetStatus("duck", UiLevel.Busy, Loc.T("Музыка приглушена", "Music is lowered"), _duck.Trigger ?? string.Empty);
        else _context.Ui.SetStatus("duck", UiLevel.Ok, Loc.T("Обычная громкость", "Normal volume"));
    }

    // #<UNRV>
    /// <summary>Все приложения, о которых знает система. Музыкальные отмечены.</summary>
    private void ShowPlayers(IEnumerable<MediaSession> sessions)
    {
        var apps = List("musicApps");
        _context.Ui.SetItems("players", sessions.DistinctBy(session => session.AppId).Select(session => new UiItem(session.AppId, session.AppId)
        {
            Icon = "E8D6",
            Detail = session.Title,
            Selected = AppNames.MatchesAny(session.AppId, apps),
        }));
    }

    /// <inheritdoc/>
    public void OnLanguageChanged() => PushState();

    /// <inheritdoc/>
    public IEnumerable<UiPage> GetPages()
    {
        ShowPlayers(_source.ReadAsync().GetAwaiter().GetResult());
        PushState();
        ShowDuck();

        yield return Ui.Page("main", Loc.T("Сейчас", "Now"), "E8D6",
            Ui.Media("track", "track", "player.thumbnail"),
            Ui.Status("duck"),
            Ui.Text(Loc.T("Приложения, о которых знает Windows", "Apps Windows knows about"), "subtitle"),
            Ui.Items("players", "players", Loc.T("Сейчас ни одного", "None right now")),
            Ui.Text(Loc.T("Галочка у тех, что подходят под настройку «Музыкальные приложения».", "The check mark shows apps that match the \"Music apps\" setting."), "caption"));
    }

    // #<UNRV>
    /// <inheritdoc/>
    public void OnUiEvent(UiEvent uiEvent)
    {
        if (uiEvent is { NodeId: "track", Event: "click" }) _ = TryAsync(() => ControlAsync(uiEvent.Value));
    }

    /// <summary>Звук через возможность audio.devices.</summary>
    private sealed class BusAudioSessions(IHubBus bus) : IAudioSessions
    {
        private const string Target = "cap:audio.devices";

        public async Task<IReadOnlyList<AudioSession>> ListAsync() =>
            (await bus.CallAsync(Target, "sessions.list")).AsJson<List<AudioSession>>() ?? [];

        public async Task SetVolumeAsync(string process, double volume, int fadeMs) =>
            await bus.CallAsync(Target, "sessions.volume", HubPayload.Json(new { process, volume, fadeMs }));
    }

    /// <summary>Хранит прежнюю громкость в конфиге плагина.</summary>
    private sealed class ConfigDuckMemory(IPluginConfig config) : IDuckMemory
    {
        public string? Process
        {
            get => config.Get<string>("duckedProcess") is { Length: > 0 } value ? value : null;
            set => config.Set("duckedProcess", value ?? string.Empty);
        }

        public double? Volume
        {
            get => config.Get<double?>("duckedVolume");
            set => config.Set("duckedVolume", value);
        }
    }
}
