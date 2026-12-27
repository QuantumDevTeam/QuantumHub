namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Активный статус. Копия записи из сервисной части: общий только JSON.</summary>
public sealed record PresenceItem(string Id, string Label, string Color, long SinceUnixMs);

/// <summary>Настройки строки.</summary>
public sealed record PresenceHudSettings(int MarginRight, int MarginBottom, int MaxBadges, bool HideInFullscreen);

/// <summary>Ответ presence.get и тело presence.changed.</summary>
public sealed record PresenceSnapshot(
    bool Enabled,
    PresenceItem? Primary,
    List<PresenceItem> Badges,
    long ChangedUnixMs,
    PresenceHudSettings Hud);

/// <summary>Одно изменение главного статуса.</summary>
public sealed record PresenceChange(long UnixMs, string? StatusId, string? Label);

/// <summary>Ручной статус в ответе manual.get.</summary>
public sealed record ManualStatus(string Id, string Label, string Color, bool Active);

/// <summary>Одно условие статуса.</summary>
public sealed record StatusCondition(
    string Kind,
    bool Negate = false,
    double? Number = null,
    int? Seconds = null,
    int? ForSeconds = null,
    List<string>? Processes = null);

/// <summary>Пользовательский статус.</summary>
public sealed record StatusDefinition(
    string Id,
    string Label,
    string Color,
    bool Enabled = true,
    bool Badge = false,
    bool Manual = false,
    int HoldSeconds = 0,
    string Match = "all",
    List<StatusCondition>? Conditions = null);
