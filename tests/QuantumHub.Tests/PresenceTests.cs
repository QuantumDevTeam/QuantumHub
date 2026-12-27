using QuantumHub.Plugin.Presence;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Движок статусов Presence: время и состояние системы подставляются.</summary>
public sealed class PresenceTests
{
    private const long Start = 1_000_000;

    private static readonly PresenceHudSettings Hud = new(20, 8, 1, true);

    private readonly PresenceEngine _engine = new();

    private static StatusDefinition Status(string id, StatusCondition condition, bool badge = false, int hold = 0) =>
        new(id, id, "#FFFFFF", Badge: badge, HoldSeconds: hold, Conditions: [condition]);

    private static PresenceInputs Input(double volume = 0, bool muted = false, bool sound = false, string? process = null,
        bool away = false, bool vr = false, double after = 0) =>
        new(volume, true, muted, sound, process, away, vr, Start + (long)(after * 1000));

    private PresenceSnapshot Evaluate(StatusDefinition[] statuses, PresenceInputs input, bool enabled = true) =>
        _engine.Evaluate(statuses, input, enabled, Hud);

    [Fact]
    public void The_upper_status_wins()
    {
        StatusDefinition[] statuses = [Status("vr", new("vr")), Status("loud", new("volume", Number: 30))];

        Assert.Equal("vr", Evaluate(statuses, Input(volume: 0.5, vr: true)).Primary?.Id);
        Assert.Equal("loud", Evaluate(statuses, Input(volume: 0.5)).Primary?.Id);
    }

    [Fact]
    public void Badges_do_not_compete_for_the_main_place_and_are_limited()
    {
        StatusDefinition[] statuses =
        [
            Status("vr", new("vr"), badge: true),
            Status("sound", new("sound"), badge: true),
            Status("loud", new("volume", Number: 30)),
        ];

        var snapshot = Evaluate(statuses, Input(volume: 0.5, sound: true, vr: true));

        Assert.Equal("loud", snapshot.Primary?.Id);
        Assert.Equal("vr", Assert.Single(snapshot.Badges).Id);
    }

    [Fact]
    public void A_condition_has_to_last_and_starts_over_after_a_break()
    {
        StatusDefinition[] statuses = [Status("focus", new("process", Processes: ["Rider64"], ForSeconds: 10))];

        Assert.Null(Evaluate(statuses, Input(process: "rider64")).Primary);
        Assert.Null(Evaluate(statuses, Input(process: "rider64", after: 9)).Primary);
        Assert.NotNull(Evaluate(statuses, Input(process: "rider64", after: 10)).Primary);
        Assert.Null(Evaluate(statuses, Input(process: "chrome", after: 11)).Primary);
        Assert.Null(Evaluate(statuses, Input(process: "rider64", after: 12)).Primary);
    }

    [Fact]
    public void A_status_is_held_after_its_condition_is_gone()
    {
        StatusDefinition[] statuses = [Status("vr", new("vr"), hold: 15)];

        var active = Evaluate(statuses, Input(vr: true)).Primary;
        var held = Evaluate(statuses, Input(after: 14)).Primary;

        Assert.Equal(active?.SinceUnixMs, held?.SinceUnixMs);
        Assert.Null(Evaluate(statuses, Input(after: 15)).Primary);
    }

    [Fact]
    public void Muted_sound_is_silence_and_negation_inverts_a_condition()
    {
        Assert.Null(Evaluate([Status("loud", new("volume", Number: 30))], Input(volume: 1, muted: true)).Primary);
        Assert.NotNull(Evaluate([Status("active", new("idle", Negate: true))], Input()).Primary);
        Assert.NotNull(Evaluate([Status("away", new("idle"))], Input(away: true)).Primary);
        Assert.Null(Evaluate([Status("away", new("idle"))], Input()).Primary);
    }

    // #<UNRV>
    [Fact]
    public void Editing_statuses_does_not_restart_what_has_not_changed()
    {
        var focus = new StatusCondition("process", Processes: ["rider64"], ForSeconds: 10);
        Evaluate([Status("focus", focus)], Input(process: "rider64"));

        StatusDefinition[] edited =
        [
            Status("new", new("vr")),
            new("focus", "Renamed", "#000000", Conditions: [new("idle", Negate: true), focus with { Processes = ["rider64"] }]),
        ];

        Assert.Equal("Renamed", Evaluate(edited, Input(process: "rider64", after: 10)).Primary?.Label);
    }

    // #<UNRV>
    [Fact]
    public void A_changed_condition_and_a_disabled_status_start_over()
    {
        StatusDefinition[] statuses = [Status("focus", new("process", Processes: ["rider64"], ForSeconds: 10))];
        Evaluate(statuses, Input(process: "rider64"));

        StatusDefinition[] other = [Status("focus", new("process", Processes: ["rider64", "code"], ForSeconds: 10))];
        Assert.Null(Evaluate(other, Input(process: "rider64", after: 10)).Primary);

        Evaluate([other[0] with { Enabled = false }], Input(process: "rider64", after: 15));
        Assert.Null(Evaluate(other, Input(process: "rider64", after: 21)).Primary);
    }

    // #<UNRV>
    [Fact]
    public void A_manual_status_shows_only_while_it_is_turned_on()
    {
        StatusDefinition[] statuses = [new("busy", "Busy", "#FFFFFF", Manual: true, Conditions: [new("vr")])];

        Assert.Null(Evaluate(statuses, Input(vr: true)).Primary);
        Assert.Equal("busy", Evaluate(statuses, Input() with { ManualActive = new HashSet<string> { "busy" } }).Primary?.Id);
        Assert.Null(Evaluate(statuses, Input(after: 1)).Primary);
    }

    [Fact]
    public void Nothing_is_shown_while_presence_is_off()
    {
        var snapshot = Evaluate([Status("vr", new("vr"))], Input(vr: true), enabled: false);

        Assert.False(snapshot.Enabled);
        Assert.Null(snapshot.Primary);
    }
}
