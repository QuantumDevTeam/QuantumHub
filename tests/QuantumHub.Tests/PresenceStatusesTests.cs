// #<UNRV>
using System.Text.Json;
using System.Text.Json.Nodes;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Plugin.Presence;
using QuantumHub.Plugin.Presence.Ui;
using Xunit;
using StatusCondition = QuantumHub.Plugin.Presence.StatusCondition;
using StatusDefinition = QuantumHub.Plugin.Presence.StatusDefinition;

namespace QuantumHub.Tests;

/// <summary>Хранение статусов и их правка: страница без интерфейса поверх настоящего хранилища.</summary>
public sealed class PresenceStatusesTests
{
    private readonly MemoryConfig _config = new();
    private readonly List<string> _warnings = [];
    private readonly StatusStore _store;
    private readonly StatusesSession _session;
    private Func<string, Task> _beforeCall = _ => Task.CompletedTask;

    public PresenceStatusesTests()
    {
        _store = new StatusStore(_config, _warnings.Add);
        _store.Load();
        _session = new StatusesSession(CallAsync);
    }

    [Fact]
    public async Task Edits_do_not_work_until_they_are_saved()
    {
        await _session.LoadAsync();
        Rename("Edited");
        await _session.FlushAsync();

        Assert.True(_session.Dirty);
        Assert.Equal("Deep Flow", _store.Statuses[0].Label);

        await _session.SaveAsync();

        Assert.False(_session.Dirty);
        Assert.Equal("Edited", _store.Statuses[0].Label);
        Assert.Null(_store.GetDraft());
    }

    [Fact]
    public async Task A_draft_is_still_there_when_the_page_opens_again()
    {
        await _session.LoadAsync();
        Rename("Edited");
        await _session.FlushAsync();

        var reopened = new StatusesSession(CallAsync);
        await reopened.LoadAsync();

        Assert.True(reopened.Dirty);
        Assert.Equal("Edited", reopened.Statuses[0].Label);
    }

    [Fact]
    public async Task Cancel_brings_the_working_statuses_back()
    {
        await _session.LoadAsync();
        Rename("Edited");
        _session.Statuses.RemoveAt(1);
        await _session.FlushAsync();

        await _session.CancelAsync();

        Assert.False(_session.Dirty);
        Assert.Equal(["deep-flow", "dnd"], _session.Statuses.Select(status => status.Id));
        Assert.Equal("Deep Flow", _session.Statuses[0].Label);
        Assert.Null(_store.GetDraft());
    }

    [Fact]
    public async Task Nothing_is_written_before_the_statuses_are_loaded()
    {
        _beforeCall = _ => throw new HubCallException(StatusCode.Unavailable, "no hub");
        await Assert.ThrowsAsync<HubCallException>(_session.LoadAsync);
        _beforeCall = _ => Task.CompletedTask;

        _session.Touch();
        await _session.FlushAsync();
        await _session.SaveAsync();

        Assert.Equal(2, _store.Statuses.Count);
        Assert.Null(_store.GetDraft());
    }

    [Fact]
    public async Task An_edit_made_while_saving_stays_in_the_draft()
    {
        await _session.LoadAsync();
        Rename("First");
        var saving = new TaskCompletionSource();
        _beforeCall = method => method == "statuses.set" ? saving.Task : Task.CompletedTask;

        var save = _session.SaveAsync();
        Rename("Second");
        saving.SetResult();
        await save;
        await _session.FlushAsync();

        Assert.Equal("First", _store.Statuses[0].Label);
        Assert.True(_session.Dirty);
        Assert.Equal("Second", _store.GetDraft()![0].Label);
    }

    [Fact]
    public async Task A_rejected_save_keeps_both_the_statuses_and_the_draft()
    {
        await _session.LoadAsync();
        Rename(" ");
        await _session.FlushAsync();

        Assert.False(_session.Statuses[0].IsValid);
        await Assert.ThrowsAsync<HubCallException>(_session.SaveAsync);

        Assert.True(_session.Dirty);
        Assert.Equal("Deep Flow", _store.Statuses[0].Label);
        Assert.NotNull(_store.GetDraft());
    }

    [Fact]
    public void Missing_thresholds_become_the_defaults()
    {
        _store.Save([Status("a", new StatusCondition("volume")), Status("b", new StatusCondition("idle"))]);

        Assert.Equal(30, _store.Statuses[0].Conditions![0].Number);
        Assert.Equal(120, _store.Statuses[1].Conditions![0].Seconds);
    }

    [Fact]
    public void Process_names_lose_the_extension_and_cannot_be_empty()
    {
        _store.Save([Status("a", new StatusCondition("process", Processes: [" Code.exe ", ""]))]);

        Assert.Equal(["Code"], _store.Statuses[0].Conditions![0].Processes!);
        Assert.Throws<HubCallException>(() => _store.Save([Status("a", new StatusCondition("process", Processes: [" "]))]));
    }

    [Fact]
    public void Manual_statuses_survive_a_restart_and_go_away_with_the_status()
    {
        _store.Save([Status("busy") with { Manual = true }]);
        _store.SetManual("busy", true);

        var restarted = new StatusStore(_config, _warnings.Add);
        restarted.Load();
        Assert.Contains("busy", restarted.ManualActive);
        Assert.Throws<HubCallException>(() => restarted.SetManual("deep-flow", true));

        restarted.Save([Status("busy")]);
        Assert.Empty(restarted.ManualActive);
    }

    [Fact]
    public void Unreadable_statuses_are_reported_and_not_overwritten()
    {
        _config.Set(StatusStore.StatusesKey, "{ broken");

        _store.Load();

        Assert.Equal(2, _store.Statuses.Count);
        Assert.Single(_warnings);
        Assert.Equal("{ broken", _config.Get<string>(StatusStore.StatusesKey));
    }

    private static StatusDefinition Status(string id, params StatusCondition[] conditions) =>
        new(id, id, "#FFFFFF", Conditions: conditions);

    private void Rename(string label)
    {
        _session.Statuses[0].Label = label;
        _session.Touch();
    }

    /// <summary>То же, что делает плагин, только без хаба.</summary>
    private async Task<HubPayload> CallAsync(string method, HubPayload payload)
    {
        await _beforeCall(method);
        switch (method)
        {
            case "statuses.get": return HubPayload.Json(_store.Statuses);
            case "statuses.set": _store.Save(payload.AsJson<StatusDefinition[]>()); break;
            case "statuses.draft.get": return HubPayload.Json(_store.GetDraft());
            case "statuses.draft.set": _store.SetDraft(payload.AsJson<StatusDefinition[]>()); break;
            case "statuses.draft.clear": _store.ClearDraft(); break;
            default: throw new HubCallException(StatusCode.NotFound, method);
        }

        return HubPayload.Empty;
    }

    private sealed class MemoryConfig : IPluginConfig
    {
        private readonly JsonObject _values = [];

        public event Action<string>? Changed;

        public T? Get<T>(string key, T? fallback = default) =>
            _values[key] is { } node ? node.Deserialize<T>() : fallback;

        public void Set<T>(string key, T value)
        {
            _values[key] = JsonSerializer.SerializeToNode(value);
            Changed?.Invoke(key);
        }

        public JsonObject Snapshot() => _values.DeepClone().AsObject();
    }
}
