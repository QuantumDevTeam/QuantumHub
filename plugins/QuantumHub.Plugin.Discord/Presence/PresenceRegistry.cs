using System.Text.Json.Nodes;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Plugin.Discord.Presence;

/// <summary>
/// Кто из аппов подключён и что каждый хочет показать. Только хранение: кого и когда показывать, решает
/// <see cref="PresenceConveyor"/>, а с Discord говорит <see cref="IPresenceSink"/>.
/// </summary>
public sealed class PresenceRegistry
{
    /// <summary>Discord принимает только числовые Client ID.</summary>
    private const int MaxClientIdLength = 32;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, PresenceApp> _apps = [];
    private long _order;

    /// <summary>Список или активность изменились.</summary>
    public event Action? Changed;

    /// <summary>Все аппы в порядке регистрации.</summary>
    public IReadOnlyList<PresenceApp> Snapshot()
    {
        lock (_gate) return _apps.Values.OrderBy(app => app.Order).ToList();
    }

    /// <summary>Проверяет Client ID.</summary>
    /// <param name="clientId">Client ID.</param>
    /// <returns>Он же без пробелов по краям.</returns>
    /// <exception cref="ArgumentException">Пуст или не похож на настоящий.</exception>
    public static string ValidClientId(string? clientId)
    {
        var trimmed = clientId?.Trim() ?? string.Empty;
        return trimmed.Length is 0 or > MaxClientIdLength || !trimmed.All(char.IsAsciiDigit)
            ? throw new ArgumentException(Loc.T("Нужен Client ID приложения Discord: одни цифры.", "A Discord application Client ID is required: digits only."))
            : trimmed;
    }

    /// <summary>Регистрирует апп или меняет его описание. Повторная регистрация сохраняет активность и место в очереди.</summary>
    /// <param name="owner">Кто регистрирует.</param>
    /// <param name="request">Описание аппа.</param>
    /// <returns>Апп.</returns>
    /// <exception cref="ArgumentException">Client ID пуст или не похож на настоящий.</exception>
    public PresenceApp Register(string owner, PresenceRegistration request)
    {
        var clientId = ValidClientId(request.ClientId);
        var duration = request.DurationSeconds is > 0 and var seconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;
        var id = PresenceApp.MakeId(owner, request.Key);
        var name = string.IsNullOrWhiteSpace(request.Name) ? id : request.Name.Trim();
        var slot = PresenceSlots.Parse(request.Slot);

        PresenceApp app;
        lock (_gate)
        {
            app = _apps.TryGetValue(id, out var existing)
                ? existing with { Name = name, ClientId = clientId, Slot = slot, Duration = duration }
                : new PresenceApp(id, owner, name, clientId, slot, duration, null, ++_order);
            if (app == existing) return app;
            _apps[id] = app;
        }

        Changed?.Invoke();
        return app;
    }

    /// <summary>Меняет то, что показывает апп.</summary>
    /// <param name="owner">Владелец.</param>
    /// <param name="key">Имя аппа.</param>
    /// <param name="activity">Активность. <see langword="null"/> значит, что показывать нечего.</param>
    /// <exception cref="KeyNotFoundException">Апп не зарегистрирован.</exception>
    public void SetActivity(string owner, string? key, JsonObject? activity)
    {
        var id = PresenceApp.MakeId(owner, key);
        var copy = activity?.DeepClone().AsObject();
        lock (_gate)
        {
            if (!_apps.TryGetValue(id, out var app))
                throw new KeyNotFoundException(Loc.T($"Апп {id} не зарегистрирован: сначала вызови app.register.", $"App {id} is not registered: call app.register first."));
            if (JsonNode.DeepEquals(app.Activity, copy)) return;
            _apps[id] = app with { Activity = copy };
        }

        Changed?.Invoke();
    }

    /// <summary>Убирает апп.</summary>
    /// <param name="owner">Владелец.</param>
    /// <param name="key">Имя аппа.</param>
    /// <returns>Был ли такой апп.</returns>
    public bool Unregister(string owner, string? key)
    {
        bool removed;
        lock (_gate) removed = _apps.Remove(PresenceApp.MakeId(owner, key));
        if (removed) Changed?.Invoke();
        return removed;
    }

    /// <summary>Убирает все аппы владельца: плагин остановлен или клиент отключился.</summary>
    /// <param name="owner">Владелец.</param>
    /// <returns>Было ли что убирать.</returns>
    public bool RemoveOwner(string owner)
    {
        int removed;
        lock (_gate)
        {
            var ids = _apps.Values.Where(app => app.Owner == owner).Select(app => app.Id).ToList();
            foreach (var id in ids) _apps.Remove(id);
            removed = ids.Count;
        }

        if (removed > 0) Changed?.Invoke();
        return removed > 0;
    }
}
