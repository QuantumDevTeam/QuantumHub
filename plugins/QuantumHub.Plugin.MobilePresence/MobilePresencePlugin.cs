// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Mobile;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.MobilePresence;

/// <summary>Статусы Presence с телефона: что показано сейчас, общий выключатель и ручные статусы.</summary>
[HubPlugin]
public sealed class MobilePresencePlugin : PhonePanelPlugin
{
    private const string Presence = "cap:user.presence";
    private const string ManualPrefix = "manual:";

    /// <inheritdoc/>
    protected override string PanelId => "presence";
    /// <inheritdoc/>
    protected override string Title => Loc.T("Статусы", "Presence");
    /// <inheritdoc/>
    protected override int Order => 50;
    /// <inheritdoc/>
    protected override IReadOnlyList<string> Topics => ["presence.changed"];

    /// <inheritdoc/>
    protected override async Task<IReadOnlyList<PanelTile>> BuildAsync(CancellationToken token) => Tiles(
        await ReadAsync<PresenceState>(Presence, "presence.get", token) ?? new(false, null, null),
        await ReadAsync<List<PresenceState.Manual>>(Presence, "manual.get", token) ?? []);

    /// <summary>Плитки по состоянию.</summary>
    /// <param name="state">Что показано сейчас.</param>
    /// <param name="manual">Ручные статусы.</param>
    public static IReadOnlyList<PanelTile> Tiles(PresenceState state, IReadOnlyList<PresenceState.Manual> manual)
    {
        var badges = string.Join(" · ", (state.Badges ?? []).Select(badge => badge.Label));
        var tiles = new List<PanelTile>
        {
            new(string.Empty, Loc.T("Сейчас", "Now"), state.Primary?.Label ?? Loc.T("Без статуса", "No status"), badges.Length > 0 ? badges : null, state is { Enabled: true, Primary: not null } ? "accent" : "normal", Size: "full"),
            new("enabled", Loc.T("Показывать статусы", "Show statuses"), state.Enabled ? Loc.T("Включено", "On") : Loc.T("Выключено", "Off"), Size: "full") { Kind = PanelKind.Toggle, Checked = state.Enabled, Widget = manual.Count > 0 ? false : null },
        };
        if (manual.Count > 0) tiles.Add(new PanelTile(string.Empty, Loc.T("Ручные статусы", "Manual statuses"), Size: "full") { Kind = PanelKind.Header });
        tiles.AddRange(manual.Select(status => new PanelTile(ManualPrefix + status.Id, status.Active ? Loc.T("Включён", "On") : Loc.T("Выключен", "Off"), status.Label, Tone: status.Active ? "accent" : "normal")));
        return tiles;
    }

    /// <inheritdoc/>
    protected override async Task<string?> PressAsync(PanelPress press, CancellationToken token)
    {
        if (press.Tile == "enabled")
        {
            await Context.Bus.CallAsync(Presence, "enabled.set", HubPayload.Json(new { enabled = press.IsOn }), token: token);
        }
        else if (press.Tile.StartsWith(ManualPrefix, StringComparison.Ordinal))
        {
            var id = press.Tile[ManualPrefix.Length..];
            var manual = await ReadAsync<List<PresenceState.Manual>>(Presence, "manual.get", token) ?? [];
            if (manual.FirstOrDefault(status => status.Id == id) is { } found)
                await Context.Bus.CallAsync(Presence, "manual.set", HubPayload.Json(new { id, active = !found.Active }), token: token);
        }

        // Ручной статус может быть не главным, и своего события тогда не будет.
        PanelChanged();
        return null;
    }
}
