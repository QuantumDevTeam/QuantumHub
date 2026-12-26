namespace QuantumHub.Plugin.Presence;

/// <summary>Всё, что движок знает о мире в данный момент.</summary>
/// <param name="VolumeLevel">Громкость 0..1.</param>
/// <param name="VolumeAvailable">Удалось ли прочитать громкость.</param>
/// <param name="Muted">Выключен ли звук.</param>
/// <param name="SoundPlaying">Идёт ли звук хотя бы в одном приложении.</param>
/// <param name="Process">Процесс активного окна.</param>
/// <param name="IdleSeconds">Сколько секунд не было ввода.</param>
/// <param name="VrActive">Запущен ли VR.</param>
/// <param name="NowUnixMs">Момент проверки.</param>
public sealed record PresenceInputs(
    double VolumeLevel,
    bool VolumeAvailable,
    bool Muted,
    bool SoundPlaying,
    string? Process,
    double IdleSeconds,
    bool VrActive,
    long NowUnixMs);

/// <summary>
/// Считает активные статусы по условиям. Состояние (сколько условие уже держится, когда статус
/// стал активным) живёт здесь, поэтому движок один на плагин.
/// </summary>
public sealed class PresenceEngine
{
    private readonly Dictionary<string, long> _trueSince = new();
    private readonly Dictionary<string, long> _lastMatched = new();
    private readonly Dictionary<string, long> _activeSince = new();
    private string? _lastPrimaryId;
    private long _changedUnixMs;

    /// <summary>Забыть всё, что накопилось: условия и активные статусы пересчитаются заново.</summary>
    public void Reset()
    {
        _trueSince.Clear();
        _lastMatched.Clear();
        _activeSince.Clear();
        _lastPrimaryId = null;
        _changedUnixMs = 0;
    }

    /// <summary>Считает, что показывать сейчас.</summary>
    public PresenceSnapshot Evaluate(
        IReadOnlyList<StatusDefinition> definitions,
        PresenceInputs input,
        bool enabled,
        PresenceHudSettings hud)
    {
        if (_changedUnixMs == 0) _changedUnixMs = input.NowUnixMs;

        var states = new List<PresenceItem>();
        var badges = new List<PresenceItem>();

        foreach (var definition in definitions)
        {
            if (!definition.Enabled) continue;

            var matched = !definition.Manual && Matches(definition, input);
            var active = matched || Held(definition, input.NowUnixMs);

            if (matched) _lastMatched[definition.Id] = input.NowUnixMs;
            if (!active)
            {
                _activeSince.Remove(definition.Id);
                continue;
            }

            if (!_activeSince.TryGetValue(definition.Id, out var since))
                _activeSince[definition.Id] = since = input.NowUnixMs;

            var item = new PresenceItem(definition.Id, definition.Label, definition.Color, since);
            if (definition.Badge) badges.Add(item);
            else states.Add(item);
        }

        var primary = states.FirstOrDefault();
        if (!enabled)
            return new PresenceSnapshot(false, null, [], _changedUnixMs == 0 ? input.NowUnixMs : _changedUnixMs, hud);

        if (primary?.Id != _lastPrimaryId)
        {
            _lastPrimaryId = primary?.Id;
            _changedUnixMs = input.NowUnixMs;
        }

        var shownBadges = badges.Take(Math.Max(0, hud.MaxBadges)).ToList();
        return new PresenceSnapshot(true, primary, shownBadges,
            _changedUnixMs == 0 ? input.NowUnixMs : _changedUnixMs, hud);
    }

    /// <summary>Условия статуса: все или хотя бы одно, с учётом forSeconds.</summary>
    private bool Matches(StatusDefinition definition, PresenceInputs input)
    {
        var conditions = definition.Conditions ?? [];
        if (conditions.Count == 0) return false;

        var results = new bool[conditions.Count];
        for (var i = 0; i < conditions.Count; i++)
        {
            var condition = conditions[i];
            var key = $"{definition.Id}:{i}";
            if (!Test(condition, input))
            {
                _trueSince.Remove(key);
                results[i] = false;
                continue;
            }

            if (condition.ForSeconds is { } required && required > 0)
            {
                if (!_trueSince.TryGetValue(key, out var since))
                    _trueSince[key] = since = input.NowUnixMs;
                results[i] = input.NowUnixMs - since >= required * 1000L;
            }
            else
            {
                results[i] = true;
            }
        }

        return definition.Match == "any" ? results.Any(result => result) : results.All(result => result);
    }

    /// <summary>Статус ещё держится после того, как условия пропали.</summary>
    private bool Held(StatusDefinition definition, long now)
    {
        if (definition.HoldSeconds <= 0) return false;
        return _lastMatched.TryGetValue(definition.Id, out var last)
               && now - last < definition.HoldSeconds * 1000L;
    }

    private static bool Test(StatusCondition condition, PresenceInputs input)
    {
        var raw = condition.Kind switch
        {
            "volume" => input.VolumeAvailable && !input.Muted
                        && input.VolumeLevel * 100 >= (condition.Number ?? 0),
            "sound" => input.SoundPlaying && !input.Muted,
            "process" => condition.Processes is { Count: > 0 } names
                         && input.Process is { Length: > 0 } process
                         && names.Any(name => name.Equals(process, StringComparison.OrdinalIgnoreCase)),
            "idle" => input.IdleSeconds >= (condition.Seconds ?? 0),
            "vr" => input.VrActive,
            _ => false,
        };

        return condition.Negate ? !raw : raw;
    }
}
