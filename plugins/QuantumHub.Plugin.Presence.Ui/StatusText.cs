// #<UNRV>
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Статусы и условия словами.</summary>
internal static class StatusText
{
    /// <summary>Виды условий в порядке показа.</summary>
    public static readonly string[] Kinds = ["volume", "sound", "process", "idle", "vr"];

    /// <summary>Название вида условия.</summary>
    /// <param name="kind">Вид.</param>
    public static string Kind(string kind) => kind switch
    {
        "volume" => Loc.T("Громкость", "Volume"),
        "sound" => Loc.T("Звук", "Sound"),
        "process" => Loc.T("Окно", "Window"),
        "idle" => Loc.T("Простой", "Idle time"),
        "vr" => "VR",
        _ => kind,
    };

    /// <summary>Продолжение фразы после вида: прямое или обратное.</summary>
    /// <param name="kind">Вид условия.</param>
    /// <param name="negate">Обратное ли условие.</param>
    public static string Relation(string kind, bool negate) => (kind, negate) switch
    {
        ("volume", false) => Loc.T("не ниже", "at least"),
        ("volume", true) => Loc.T("ниже", "below"),
        ("sound", false) => Loc.T("играет", "is playing"),
        ("sound", true) => Loc.T("не играет", "is not playing"),
        ("process", false) => Loc.T("в фокусе", "is in focus"),
        ("process", true) => Loc.T("не в фокусе", "is not in focus"),
        ("idle", false) => Loc.T("не меньше", "at least"),
        ("idle", true) => Loc.T("меньше", "less than"),
        ("vr", false) => Loc.T("запущен", "is running"),
        ("vr", true) => Loc.T("не запущен", "is not running"),
        _ => string.Empty,
    };

    /// <summary>Условие одной фразой.</summary>
    /// <param name="condition">Условие.</param>
    public static string Describe(ConditionDraft condition)
    {
        var relation = Relation(condition.Kind, condition.Negate);
        var text = condition.Kind switch
        {
            "volume" => $"{Loc.T("громкость", "volume")} {relation} {condition.Number:0}%",
            "idle" => $"{Loc.T("простой", "idle time")} {relation} {Duration(condition.Seconds)}",
            "process" => $"{(condition.Processes.Count > 0 ? string.Join(", ", condition.Processes) : "?")} {relation}",
            "sound" => $"{Loc.T("звук", "sound")} {relation}",
            _ => $"{Kind(condition.Kind)} {relation}",
        };
        return condition.ForSeconds > 0
            ? Loc.T($"{text} дольше {Duration(condition.ForSeconds)}", $"{text} for {Duration(condition.ForSeconds)}")
            : text;
    }

    /// <summary>Когда показывается статус.</summary>
    /// <param name="status">Статус.</param>
    public static string Describe(StatusDraft status)
    {
        var parts = new List<string>();
        if (!status.Enabled) parts.Add(Loc.T("выключен", "off"));
        if (status.Badge) parts.Add(Loc.T("бейдж", "badge"));
        if (status.Manual) parts.Add(Loc.T("включается вручную", "turned on by hand"));
        else if (status.Conditions.Count == 0) parts.Add(Loc.T("без условий не появится", "never shows without conditions"));
        else
            parts.Add(string.Join(status.Match == "any" ? Loc.T(" или ", " or ") : Loc.T(" и ", " and "),
                status.Conditions.Select(Describe)));
        return string.Join(" · ", parts);
    }

    /// <summary>Длительность: «45 с», «5 мин», «1 мин 30 с».</summary>
    /// <param name="seconds">Секунды.</param>
    public static string Duration(int seconds)
    {
        var minutes = seconds / 60;
        var rest = seconds % 60;
        var secondsText = Loc.T($"{rest} с", $"{rest} sec");
        if (minutes == 0) return secondsText;
        var minutesText = Loc.T($"{minutes} мин", $"{minutes} min");
        return rest == 0 ? minutesText : $"{minutesText} {secondsText}";
    }

    /// <summary>Сколько прошло времени: «&lt; 1 мин», «5 мин», «2 ч 05 мин».</summary>
    /// <param name="elapsed">Прошедшее время.</param>
    public static string Elapsed(TimeSpan elapsed)
    {
        var minutes = Math.Max(0, (long)elapsed.TotalMinutes);
        if (minutes < 1) return Loc.T("< 1 мин", "< 1 min");
        return minutes < 60
            ? Loc.T($"{minutes} мин", $"{minutes} min")
            : Loc.T($"{minutes / 60} ч {minutes % 60:00} мин", $"{minutes / 60} h {minutes % 60:00} min");
    }
}
