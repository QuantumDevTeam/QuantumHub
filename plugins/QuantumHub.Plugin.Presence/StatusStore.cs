// #<UNRV>
using System.Text.Json;
using System.Text.RegularExpressions;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Presence;

/// <summary>
/// Статусы пользователя в настройках плагина: рабочие, черновик редактора и включённые вручную. Черновик ни на что
/// не влияет, пока его не сохранят.
/// </summary>
/// <param name="config">Настройки плагина.</param>
/// <param name="warn">Куда сообщить, что сохранённое не читается.</param>
public sealed class StatusStore(IPluginConfig config, Action<string> warn)
{
    /// <summary>Ключ рабочих статусов.</summary>
    public const string StatusesKey = "statuses";

    /// <summary>Ключ черновика.</summary>
    public const string DraftKey = "statusesDraft";

    /// <summary>Ключ списка статусов, включённых вручную.</summary>
    public const string ManualKey = "manualActive";

    private const double DefaultVolume = 30;
    private const int DefaultIdleSeconds = 120;

    private volatile IReadOnlyList<StatusDefinition> _statuses = [];
    private volatile IReadOnlySet<string> _manualActive = new HashSet<string>();

    /// <summary>Рабочие статусы по убыванию приоритета.</summary>
    public IReadOnlyList<StatusDefinition> Statuses => _statuses;

    /// <summary>Id статусов, включённых вручную.</summary>
    public IReadOnlySet<string> ManualActive => _manualActive;

    /// <summary>Читает настройки. В первый раз записывает статусы по умолчанию.</summary>
    public void Load()
    {
        var saved = Read<StatusDefinition[]>(StatusesKey);
        if (saved is null && string.IsNullOrWhiteSpace(config.Get(StatusesKey, string.Empty)))
        {
            saved = Defaults();
            Write(StatusesKey, saved);
        }

        _statuses = Normalize(saved ?? Defaults());
        _manualActive = new HashSet<string>(Read<string[]>(ManualKey) ?? []);
    }

    /// <summary>Заменяет рабочие статусы. Черновик после этого не нужен и удаляется.</summary>
    /// <param name="statuses">Новые статусы. Неверные отвергаются целиком: <see cref="HubCallException"/>.</param>
    public void Save(StatusDefinition[]? statuses)
    {
        Validate(statuses);
        var normalized = Normalize(statuses!);
        _statuses = normalized;
        Write(StatusesKey, normalized);
        ClearDraft();

        var manual = normalized.Where(status => status.Manual).Select(status => status.Id).ToHashSet();
        if (!_manualActive.IsSubsetOf(manual)) SaveManual(_manualActive.Where(manual.Contains));
    }

    /// <summary>Черновик редактора. <see langword="null"/>, если его нет.</summary>
    public StatusDefinition[]? GetDraft() => Read<StatusDefinition[]>(DraftKey);

    /// <summary>Запоминает черновик. Он не проверяется: в нём может быть недописанный статус.</summary>
    /// <param name="draft">Что сейчас в редакторе.</param>
    public void SetDraft(StatusDefinition[]? draft)
    {
        if (draft is null) throw Invalid("Пустой список статусов.", "Empty status list.");
        Write(DraftKey, draft);
    }

    /// <summary>Удаляет черновик.</summary>
    public void ClearDraft() => config.Set(DraftKey, string.Empty);

    /// <summary>Включает или выключает ручной статус.</summary>
    /// <param name="id">Id статуса.</param>
    /// <param name="active">Включить ли.</param>
    public void SetManual(string? id, bool active)
    {
        if (!_statuses.Any(status => status.Manual && status.Id == id))
            throw new HubCallException(StatusCode.NotFound, Loc.T($"Ручного статуса {id} нет.", $"There is no manual status {id}."));

        SaveManual(active ? _manualActive.Append(id!) : _manualActive.Where(other => other != id));
    }

    private static StatusDefinition[] Defaults() =>
    [
        new("deep-flow", "Deep Flow", "#3E9BFF", HoldSeconds: 30, Conditions:
        [
            new("process", Processes: ["rider64", "rider", "code", "devenv", "idea64"], ForSeconds: 300),
            new("idle", Seconds: DefaultIdleSeconds, Negate: true),
        ]),
        new("dnd", Loc.T("Не беспокоить", "Do not disturb"), "#E5484D", HoldSeconds: 15, Conditions:
        [
            new("volume", Number: DefaultVolume, ForSeconds: 3),
            new("sound"),
        ]),
    ];

    private void SaveManual(IEnumerable<string> ids)
    {
        var active = ids.ToHashSet();
        _manualActive = active;
        Write(ManualKey, active);
    }

    private T? Read<T>(string key) where T : class
    {
        var raw = config.Get(key, string.Empty);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(raw, HubPayload.JsonOptions);
        }
        catch (JsonException ex)
        {
            warn(Loc.T($"Не удалось прочитать {key}: {ex.Message}", $"Could not read {key}: {ex.Message}"));
            return null;
        }
    }

    private void Write<T>(string key, T value) => config.Set(key, HubPayload.Json(value).AsText());

    /// <summary>Дописывает пропущенные пороги: без них условие было бы верно всегда.</summary>
    private static StatusDefinition[] Normalize(IEnumerable<StatusDefinition> statuses) => statuses
        .Select(status => status with { Conditions = (status.Conditions ?? []).Select(Normalize).ToArray() })
        .ToArray();

    private static StatusCondition Normalize(StatusCondition condition) => condition.Kind switch
    {
        "volume" => condition with { Number = condition.Number ?? DefaultVolume },
        "idle" => condition with { Seconds = condition.Seconds ?? DefaultIdleSeconds },
        "process" => condition with { Processes = (condition.Processes ?? []).Select(ProcessName).Where(name => name.Length > 0).ToArray() },
        _ => condition,
    };

    /// <summary>Windows отдаёт имя процесса без расширения, а пишут его часто с ним.</summary>
    private static string ProcessName(string name)
    {
        name = name.Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    private static void Validate(StatusDefinition[]? statuses)
    {
        if (statuses is null) throw Invalid("Пустой список статусов.", "Empty status list.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var status in statuses)
        {
            if (string.IsNullOrWhiteSpace(status.Id) || !ids.Add(status.Id))
                throw Invalid($"Плохой id статуса: {status.Id}.", $"Bad status id: {status.Id}.");
            if (string.IsNullOrWhiteSpace(status.Label))
                throw Invalid("У статуса должен быть текст.", "A status needs a label.");
            if (!Regex.IsMatch(status.Color ?? string.Empty, "^#[0-9A-Fa-f]{6}$"))
                throw Invalid($"Плохой цвет: {status.Color}.", $"Bad color: {status.Color}.");
            if (status.Match is not ("all" or "any"))
                throw Invalid("match должен быть all или any.", "match must be all or any.");
            if (status.HoldSeconds is < 0 or > 86_400)
                throw Invalid("holdSeconds вне диапазона.", "holdSeconds is out of range.");

            // Условия ручного статуса не проверяются движком, но сохраняются: вид статуса можно вернуть обратно.
            if (status.Manual) continue;
            foreach (var condition in status.Conditions ?? []) Validate(status, condition);
        }
    }

    private static void Validate(StatusDefinition status, StatusCondition condition)
    {
        if (condition.Kind is not ("volume" or "sound" or "process" or "idle" or "vr"))
            throw Invalid($"Неизвестное условие: {condition.Kind}.", $"Unknown condition: {condition.Kind}.");
        if (condition.Kind == "volume" && condition.Number is < 0 or > 100)
            throw Invalid("Громкость должна быть от 0 до 100.", "Volume must be from 0 to 100.");
        if (condition.Kind == "idle" && condition.Seconds is < 0)
            throw Invalid("Простой не может быть отрицательным.", "Idle seconds cannot be negative.");
        if (condition.ForSeconds is < 0)
            throw Invalid("forSeconds не может быть отрицательным.", "forSeconds cannot be negative.");
        if (condition.Kind == "process" && !(condition.Processes ?? []).Any(name => ProcessName(name).Length > 0))
            throw Invalid($"«{status.Label}»: условию нужен хотя бы один процесс.", $"\"{status.Label}\": the condition needs at least one process.");
    }

    private static HubCallException Invalid(string ru, string en) => new(StatusCode.InvalidArgument, Loc.T(ru, en));
}
