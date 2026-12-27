namespace QuantumHub.Plugin.Presence;

/// <summary>Одно правило статуса.</summary>
/// <param name="Kind">volume | sound | process | idle | vr.</param>
/// <param name="Negate">Инвертировать условие.</param>
/// <param name="Number">Порог громкости в процентах.</param>
/// <param name="Seconds">Порог простоя в секундах.</param>
/// <param name="ForSeconds">Сколько условие должно держаться.</param>
/// <param name="Processes">Имена процессов для условия process.</param>
public sealed record StatusCondition(
    string Kind,
    bool Negate = false,
    double? Number = null,
    int? Seconds = null,
    int? ForSeconds = null,
    IReadOnlyList<string>? Processes = null);

/// <summary>Пользовательский статус.</summary>
/// <param name="Id">Стабильный id.</param>
/// <param name="Label">Текст рядом с точкой.</param>
/// <param name="Color">Цвет точки, #RRGGBB.</param>
/// <param name="Enabled">Включён ли статус.</param>
/// <param name="Badge">Показывать вместе с главным, а не соревноваться за него.</param>
/// <param name="Manual">Ручной статус: его включает человек, условия не проверяются.</param>
/// <param name="HoldSeconds">Сколько держать после пропадания условия.</param>
/// <param name="Match">all или any.</param>
/// <param name="Conditions">Условия появления.</param>
public sealed record StatusDefinition(
    string Id,
    string Label,
    string Color,
    bool Enabled = true,
    bool Badge = false,
    bool Manual = false,
    int HoldSeconds = 0,
    string Match = "all",
    IReadOnlyList<StatusCondition>? Conditions = null);

/// <summary>Активный статус для показа.</summary>
/// <param name="Id">Id статуса.</param>
/// <param name="Label">Текст.</param>
/// <param name="Color">Цвет точки.</param>
/// <param name="SinceUnixMs">Когда статус стал активным.</param>
public sealed record PresenceItem(string Id, string Label, string Color, long SinceUnixMs);

/// <summary>Настройки внешнего вида строки.</summary>
public sealed record PresenceHudSettings(int MarginRight, int MarginBottom, int MaxBadges, bool HideInFullscreen);

/// <summary>Ответ presence.get и тело события presence.changed.</summary>
public sealed record PresenceSnapshot(
    bool Enabled,
    PresenceItem? Primary,
    IReadOnlyList<PresenceItem> Badges,
    long ChangedUnixMs,
    PresenceHudSettings Hud);

/// <summary>Одно изменение главного статуса для микроистории.</summary>
public sealed record PresenceChange(long UnixMs, string? StatusId, string? Label);

/// <summary>Ручной статус в ответе manual.get.</summary>
/// <param name="Id">Id статуса.</param>
/// <param name="Label">Текст.</param>
/// <param name="Color">Цвет точки.</param>
/// <param name="Active">Включён ли сейчас.</param>
public sealed record ManualStatus(string Id, string Label, string Color, bool Active);

/// <summary>Запрос manual.set.</summary>
/// <param name="Id">Id ручного статуса.</param>
/// <param name="Active">Включить или выключить.</param>
public sealed record ManualRequest(string Id, bool Active);

/// <summary>Запрос enabled.set.</summary>
public sealed record EnabledRequest(bool Enabled);

/// <summary>Ответ window.current и тело события activity.window.changed.</summary>
public sealed record ForegroundWindow(string Process, string Title, int ProcessId, long UnixMs);

/// <summary>Ответ idle.get и тело события activity.idle.changed.</summary>
public sealed record IdleState(double IdleSeconds, bool IsIdle);

/// <summary>Ответ vr.get и тело события activity.vr.changed.</summary>
public sealed record VrState(bool Active);

/// <summary>Элемент sessions.list, который нужен Presence.</summary>
public sealed record AudioSessionInfo(string Process, double Volume, double Peak, bool Muted);

/// <summary>Ответ volume.get.</summary>
public sealed record VolumeInfo(double Level, bool Muted, bool Available);
