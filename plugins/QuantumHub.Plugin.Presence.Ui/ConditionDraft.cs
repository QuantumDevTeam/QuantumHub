// #<UNRV>
namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Условие, которое сейчас редактируют.</summary>
internal sealed class ConditionDraft
{
    /// <summary>volume | sound | process | idle | vr.</summary>
    public string Kind { get; set; } = "volume";

    /// <summary>Условие наоборот: «ниже», «не играет».</summary>
    public bool Negate { get; set; }

    /// <summary>Порог громкости в процентах.</summary>
    public double Number { get; set; } = 30;

    /// <summary>Порог простоя в секундах.</summary>
    public int Seconds { get; set; } = 120;

    /// <summary>Сколько условие должно держаться. Ноль — срабатывает сразу.</summary>
    public int ForSeconds { get; set; }

    /// <summary>Процессы для условия process.</summary>
    public List<string> Processes { get; set; } = [];

    /// <summary>Делает черновик из сохранённого условия.</summary>
    /// <param name="condition">Сохранённое условие.</param>
    public static ConditionDraft From(StatusCondition condition)
    {
        var draft = new ConditionDraft
        {
            Kind = condition.Kind,
            Negate = condition.Negate,
            ForSeconds = condition.ForSeconds ?? 0,
            Processes = [.. condition.Processes ?? []],
        };
        if (condition.Number is { } number) draft.Number = number;
        if (condition.Seconds is { } seconds) draft.Seconds = seconds;
        return draft;
    }

    /// <summary>Условие для хаба: только то, что относится к его виду.</summary>
    public StatusCondition ToCondition() => new(
        Kind,
        Negate,
        Kind == "volume" ? Number : null,
        Kind == "idle" ? Seconds : null,
        ForSeconds > 0 ? ForSeconds : null,
        Kind == "process" ? Processes : null);
}
