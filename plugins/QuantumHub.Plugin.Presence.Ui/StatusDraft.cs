// #<UNRV>
namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Статус, который сейчас редактируют.</summary>
internal sealed class StatusDraft
{
    /// <summary>Стабильный id.</summary>
    public string Id { get; init; } = $"status-{Guid.NewGuid():N}"[..15];

    /// <summary>Текст рядом с точкой.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Цвет точки, #RRGGBB.</summary>
    public string Color { get; set; } = "#3E9BFF";

    /// <summary>Включён ли статус.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Показывать рядом с главным.</summary>
    public bool Badge { get; set; }

    /// <summary>Включается вручную, а не по условиям.</summary>
    public bool Manual { get; set; }

    /// <summary>Сколько держать после пропадания условий.</summary>
    public int HoldSeconds { get; set; }

    /// <summary>all или any.</summary>
    public string Match { get; set; } = "all";

    /// <summary>Условия появления.</summary>
    public List<ConditionDraft> Conditions { get; init; } = [];

    /// <summary>Делает черновик из сохранённого статуса.</summary>
    /// <param name="definition">Сохранённый статус.</param>
    public static StatusDraft From(StatusDefinition definition) => new()
    {
        Id = definition.Id,
        Label = definition.Label,
        Color = definition.Color,
        Enabled = definition.Enabled,
        Badge = definition.Badge,
        Manual = definition.Manual,
        HoldSeconds = definition.HoldSeconds,
        Match = definition.Match,
        Conditions = (definition.Conditions ?? []).Select(ConditionDraft.From).ToList(),
    };

    /// <summary>Статус для хаба.</summary>
    public StatusDefinition ToDefinition() => new(Id, Label.Trim(), Color, Enabled, Badge, Manual, HoldSeconds, Match,
        Conditions.Select(condition => condition.ToCondition()).ToList());

    /// <summary>Не хватает текста.</summary>
    public bool LabelMissing => string.IsNullOrWhiteSpace(Label);

    /// <summary>Не выбран ни один процесс.</summary>
    /// <param name="condition">Условие этого статуса.</param>
    public static bool ProcessMissing(ConditionDraft condition) =>
        condition.Kind == "process" && condition.Processes.All(string.IsNullOrWhiteSpace);

    /// <summary>Можно ли сохранить статус.</summary>
    public bool IsValid => !LabelMissing && (Manual || !Conditions.Any(ProcessMissing));
}
