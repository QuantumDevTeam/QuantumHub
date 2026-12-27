// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Mobile;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.MobileVr;

/// <summary>VR с телефона: куда идёт звук и спит ли Pico. Берёт готовое у <c>vr.session</c> и <c>vr.pico.sleep</c>.</summary>
[HubPlugin]
public sealed class MobileVrPlugin : PhonePanelPlugin
{
    private const string Session = "cap:vr.session";
    private const string Pico = "cap:vr.pico.sleep";

    /// <inheritdoc/>
    protected override string PanelId => "vr";
    /// <inheritdoc/>
    protected override string Title => "VR";
    /// <inheritdoc/>
    protected override int Order => 60;
    /// <inheritdoc/>
    protected override IReadOnlyList<string> Topics => ["vr.session.changed", "vr.pico.sleep.changed", "audio.default.changed"];

    /// <inheritdoc/>
    protected override async Task<IReadOnlyList<PanelTile>> BuildAsync(CancellationToken token) => Tiles(
        await ReadAsync<VrState>(Session, "session.get", token) ?? new(false, string.Empty, false, string.Empty),
        await TryReadAsync<VrState.Sleep>(Pico, "sleep.get", token));

    /// <summary>Плитки по состоянию.</summary>
    /// <param name="state">Сессия VR.</param>
    /// <param name="sleep">Режим сна Pico, если такой плагин есть.</param>
    public static IReadOnlyList<PanelTile> Tiles(VrState state, VrState.Sleep? sleep)
    {
        var tiles = new List<PanelTile>
        {
            new(string.Empty, "SteamVR", state.Active ? Loc.T("Запущен", "Running") : Loc.T("Не запущен", "Not running"), state.Status, state.Active ? "accent" : "normal", Size: "full"),
            new("audio", Loc.T("Куда идёт звук", "Where the sound goes"), Size: "full")
            {
                Kind = PanelKind.Actions,
                Options = [new PanelOption("headset", Loc.T("В шлем", "Headset"), state.OnHeadset), new PanelOption("desktop", Loc.T("На ПК", "Desktop"), !state.OnHeadset)],
            },
        };
        if (sleep is not null)
            tiles.Add(new PanelTile("sleep", Loc.T("Не давать Pico заснуть", "Keep Pico awake"), sleep.Status, Size: "full") { Kind = PanelKind.Toggle, Checked = sleep.Enabled });
        return tiles;
    }

    /// <inheritdoc/>
    protected override async Task<string?> PressAsync(PanelPress press, CancellationToken token)
    {
        if (press is { Tile: "audio", Value: "headset" or "desktop" })
            await Context.Bus.CallAsync(Session, "audio.target.set", HubPayload.Json(new { target = press.Value }), token: token);
        else if (press.Tile == "sleep")
            await Context.Bus.CallAsync(Pico, "sleep.set", HubPayload.Json(new { enabled = press.IsOn }), token: token);
        return null;
    }
}
