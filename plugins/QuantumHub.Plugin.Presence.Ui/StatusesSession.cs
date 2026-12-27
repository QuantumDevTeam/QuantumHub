// #<UNRV>
using QuantumHub.Contracts.Bus;

namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>
/// Правка статусов без интерфейса: черновик сохраняется сам, а рабочие статусы меняются только по <see cref="SaveAsync"/>.
/// Пока статусы не загружены, ничего не пишется: иначе пустой список затёр бы настоящий. Вызывать из одного потока.
/// </summary>
/// <param name="call">Вызывает метод плагина Presence.</param>
internal sealed class StatusesSession(Func<string, HubPayload, Task<HubPayload>> call)
{
    /// <summary>Вызовы идут строго по очереди: запоздавший черновик не должен лечь поверх сохранения.</summary>
    private readonly SemaphoreSlim _queue = new(1, 1);
    private int _version;
    private int _draftVersion;

    /// <summary>Статусы в том виде, в каком они сейчас в редакторе.</summary>
    public List<StatusDraft> Statuses { get; } = [];

    /// <summary>Загружены ли статусы.</summary>
    public bool Loaded { get; private set; }

    /// <summary>Отличается ли редактор от рабочих статусов.</summary>
    public bool Dirty { get; private set; }

    /// <summary>Загружает черновик, а если его нет — рабочие статусы.</summary>
    public Task LoadAsync() => InOrderAsync(ReadAsync);

    /// <summary>Отмечает, что в редакторе что-то поменяли.</summary>
    public void Touch()
    {
        if (!Loaded) return;
        Dirty = true;
        _version++;
    }

    /// <summary>Сохраняет черновик, если он изменился.</summary>
    public Task FlushAsync() => InOrderAsync(async () =>
    {
        if (!Loaded || !Dirty || _draftVersion == _version) return;
        var version = _version;
        await call("statuses.draft.set", Payload());
        _draftVersion = version;
    });

    /// <summary>Делает содержимое редактора рабочими статусами. При ошибке черновик остаётся.</summary>
    public Task SaveAsync() => InOrderAsync(async () =>
    {
        if (!Loaded) return;
        var version = _version;
        await call("statuses.set", Payload());
        // Черновик на стороне плагина уже удалён. Если за это время успели что-то поменять, он нужен снова.
        _draftVersion = version;
        Dirty = version != _version;
    });

    /// <summary>Выбрасывает черновик и возвращает рабочие статусы.</summary>
    public Task CancelAsync() => InOrderAsync(async () =>
    {
        await call("statuses.draft.clear", HubPayload.Empty);
        await ReadAsync();
    });

    private async Task ReadAsync()
    {
        var draft = (await call("statuses.draft.get", HubPayload.Empty)).AsJson<List<StatusDefinition>>();
        var statuses = draft ?? (await call("statuses.get", HubPayload.Empty)).AsJson<List<StatusDefinition>>() ?? [];

        Statuses.Clear();
        Statuses.AddRange(statuses.Select(StatusDraft.From));
        Dirty = draft is not null;
        _draftVersion = _version;
        Loaded = true;
    }

    private HubPayload Payload() => HubPayload.Json(Statuses.Select(status => status.ToDefinition()).ToList());

    private async Task InOrderAsync(Func<Task> action)
    {
        await _queue.WaitAsync();
        try
        {
            await action();
        }
        finally
        {
            _queue.Release();
        }
    }
}
