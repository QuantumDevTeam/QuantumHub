// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Mobile;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.MobileAudio;

/// <summary>Звук ПК с телефона: громкость системы и приложений, устройство вывода и микрофон. Всё делает <c>audio.devices</c>.</summary>
[HubPlugin]
public sealed class MobileAudioPlugin : PhonePanelPlugin
{
    private const string Audio = "cap:audio.devices";
    private const string AppPrefix = "app:";

    /// <inheritdoc/>
    protected override string PanelId => "audio";
    /// <inheritdoc/>
    protected override string Title => Loc.T("Звук", "Sound");
    /// <inheritdoc/>
    protected override int Order => 30;
    /// <inheritdoc/>
    protected override IReadOnlyList<string> Topics => ["audio.default.changed", "audio.volume.changed"];
    /// <summary>О громкости события нет: её меняют и колесом, и сами приложения.</summary>
    // О громкости приложений Windows отдельно не сообщает, поэтому открытый пульт её переспрашивает.
    protected override double RefreshSeconds => 1;

    /// <inheritdoc/>
    protected override async Task<IReadOnlyList<PanelTile>> BuildAsync(CancellationToken token)
    {
        var volume = ReadAsync<AudioState.SystemVolume>(Audio, "volume.get", token);
        var sessions = ReadAsync<List<AudioState.Session>>(Audio, "sessions.list", token);
        var devices = ReadAsync<AudioState.DeviceList>(Audio, "devices.list", token);
        var current = ReadAsync<AudioState.Defaults>(Audio, "devices.current", token);
        await Task.WhenAll(volume, sessions, devices, current);
        return Tiles(new AudioState(volume.Result ?? new(0, false, false), sessions.Result ?? [], devices.Result ?? new([], []), current.Result ?? new(null, null)));
    }

    /// <summary>Плитки по состоянию звука.</summary>
    /// <param name="state">Состояние.</param>
    public static IReadOnlyList<PanelTile> Tiles(AudioState state)
    {
        var tiles = new List<PanelTile>();
        if (state.Volume.Available)
        {
            tiles.Add(Slider("volume", Loc.T("Громкость ПК", "PC volume"), state.Volume.Level) with { Widget = true });
            tiles.Add(new PanelTile("sound", Loc.T("Звук ПК", "PC sound"), state.Volume.Muted ? Loc.T("Выключен", "Off") : Loc.T("Включён", "On"), Size: "full") { Kind = PanelKind.Toggle, Checked = !state.Volume.Muted, Widget = true });
        }

        tiles.Add(Choice("output", Loc.T("Устройство вывода", "Output"), state.Devices.Playback, state.Current.Playback));
        tiles.Add(Choice("input", Loc.T("Микрофон", "Microphone"), state.Devices.Recording, state.Current.Recording));
        if (state.Sessions.Count > 0) tiles.Add(new PanelTile(string.Empty, Loc.T("Приложения", "Programs"), Size: "full") { Kind = PanelKind.Header });
        // Порядок постоянный: иначе ползунок уезжал бы из-под пальца, когда приложение замолчит.
        tiles.AddRange(state.Sessions.DistinctBy(session => session.Process).OrderBy(session => session.Process, StringComparer.OrdinalIgnoreCase)
            .Select(session => Slider(AppPrefix + session.Process, session.Process, session.Volume)));
        return tiles;
    }

    private static PanelTile Slider(string id, string caption, double level) =>
        new(id, caption, $"{level * 100:0}%", Size: "full") { Kind = PanelKind.Slider, Number = Math.Round(level * 100), Unit = "%" };

    private static PanelTile Choice(string id, string caption, IReadOnlyList<AudioState.Device> devices, AudioState.Device? current) =>
        new(id, caption, current?.Name ?? "—", Enabled: devices.Count > 0, Size: "full")
        {
            Kind = PanelKind.Choice,
            Options = [.. devices.Select(device => new PanelOption(device.Id, device.Name, device.Id == current?.Id))],
        };

    /// <inheritdoc/>
    protected override async Task<string?> PressAsync(PanelPress press, CancellationToken token)
    {
        (string Method, object Body)? call = press switch
        {
            { Tile: "volume", Number: { } level } => ("volume.set", new { level = Math.Clamp(level, 0, 100) / 100 }),
            { Tile: "sound" } => ("volume.set", new { muted = !press.IsOn }),
            { Tile: "output" or "input", Value: { Length: > 0 } id } => ("devices.set", new { id }),
            { Number: { } level } when press.Tile.StartsWith(AppPrefix, StringComparison.Ordinal) =>
                ("sessions.volume", new { process = press.Tile[AppPrefix.Length..], volume = Math.Clamp(level, 0, 100) / 100, fadeMs = 0 }),
            _ => null,
        };
        if (call is { } request) await Context.Bus.CallAsync(Audio, request.Method, HubPayload.Json(request.Body), token: token);
        return null;
    }
}
