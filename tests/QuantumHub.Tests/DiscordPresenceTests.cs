using System.Text.Json;
using System.Text.Json.Nodes;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Plugin.Discord.Presence;
using QuantumHub.Plugin.DiscordStatus;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>
/// Конвейер Rich Presence: реестр аппов, очереди на позициях и соединения с Discord по Client ID. Discord здесь
/// поддельный, тот же, что в <see cref="DiscordTests"/>.
/// </summary>
public class DiscordPresenceTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;

        public void Pass(double seconds) => Now += TimeSpan.FromSeconds(seconds);
    }

    private sealed class Policy : IPresencePolicy
    {
        public HashSet<string> Disabled { get; } = [];
        public double DefaultSeconds { get; set; } = 20;

        public bool IsEnabled(PresenceApp app) => !Disabled.Contains(app.Id);

        public TimeSpan DurationOf(PresenceApp app) => app.Duration ?? TimeSpan.FromSeconds(DefaultSeconds);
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

    private readonly Clock _clock = new();
    private readonly Policy _policy = new();
    private readonly PresenceRegistry _registry = new();
    private readonly PresenceConveyor _conveyor = new();

    private static JsonObject Activity(string details) => new() { ["details"] = details };

    private PresenceApp Add(string owner, string clientId, string slot = "playing", double? seconds = null, string? details = "x", string? key = null)
    {
        var app = _registry.Register(owner, new PresenceRegistration(key, owner, clientId, slot, seconds));
        if (details is not null) _registry.SetActivity(owner, key, Activity(details));
        return app;
    }

    private string? Showing(PresenceSlot slot = PresenceSlot.Playing) =>
        _conveyor.Advance(_registry.Snapshot(), _policy, _clock.Now).GetValueOrDefault(slot)?.Id;

    [Fact]
    public void An_app_belongs_to_whoever_registered_it()
    {
        Add("acme.rider", "1", key: "code");
        Add("acme.vscode", "2", key: "code");

        Assert.Equal(["acme.rider/code", "acme.vscode/code"], _registry.Snapshot().Select(app => app.Id));
        Assert.Throws<KeyNotFoundException>(() => _registry.SetActivity("acme.vscode", "main", Activity("x")));

        Assert.True(_registry.RemoveOwner("acme.rider"));
        Assert.Equal(["acme.vscode/code"], _registry.Snapshot().Select(app => app.Id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12 34")]
    public void A_client_id_must_be_digits(string clientId) =>
        Assert.Throws<ArgumentException>(() => _registry.Register("a", new PresenceRegistration(null, null, clientId)));

    [Fact]
    public void Registering_again_keeps_the_activity_and_the_place_in_the_queue()
    {
        Add("a", "1");
        Add("b", "2");

        _registry.Register("a", new PresenceRegistration(null, "A again", "3", "playing", 7));

        var first = _registry.Snapshot()[0];
        Assert.Equal(("a/main", "A again", "3"), (first.Id, first.Name, first.ClientId));
        Assert.Equal("x", first.Activity!["details"]!.GetValue<string>());
    }

    [Fact]
    public void A_lone_app_keeps_its_slot()
    {
        Add("a", "1", seconds: 5);

        Assert.Equal("a/main", Showing());
        _clock.Pass(60);
        Assert.Equal("a/main", Showing());
    }

    [Fact]
    public void Apps_in_one_slot_take_turns_for_their_own_time()
    {
        Add("a", "1", seconds: 10);
        Add("b", "2", seconds: 30);

        Assert.Equal("a/main", Showing());
        _clock.Pass(9);
        Assert.Equal("a/main", Showing());
        _clock.Pass(1);
        Assert.Equal("b/main", Showing());
        _clock.Pass(29);
        Assert.Equal("b/main", Showing());
        _clock.Pass(1);
        Assert.Equal("a/main", Showing());
    }

    [Fact]
    public void Disabled_and_silent_apps_are_skipped()
    {
        Add("a", "1", seconds: 10);
        Add("b", "2", seconds: 10, details: null);
        Add("c", "3", seconds: 10);
        _policy.Disabled.Add("c/main");

        Assert.Equal("a/main", Showing());
        _clock.Pass(10);
        Assert.Equal("a/main", Showing());

        _policy.Disabled.Clear();
        _clock.Pass(10);
        Assert.Equal("c/main", Showing());
    }

    [Fact]
    public void When_the_current_app_goes_quiet_the_next_one_takes_over_at_once()
    {
        Add("a", "1", seconds: 60);
        Add("b", "2", seconds: 60);
        Add("c", "3", seconds: 60);
        Assert.Equal("a/main", Showing());

        _registry.SetActivity("a", null, null);

        Assert.Equal("b/main", Showing());
    }

    [Fact]
    public void Slots_are_independent()
    {
        Add("game", "1", "playing", 10);
        Add("music", "2", "listening", 10);
        Add("video", "3", "listening", 10);

        var showing = _conveyor.Advance(_registry.Snapshot(), _policy, _clock.Now);
        Assert.Equal("game/main", showing[PresenceSlot.Playing].Id);
        Assert.Equal("music/main", showing[PresenceSlot.Listening].Id);

        _clock.Pass(10);
        showing = _conveyor.Advance(_registry.Snapshot(), _policy, _clock.Now);
        Assert.Equal("game/main", showing[PresenceSlot.Playing].Id);
        Assert.Equal("video/main", showing[PresenceSlot.Listening].Id);
    }

    [Fact]
    public void Too_short_a_time_is_raised_to_the_minimum()
    {
        Add("a", "1", seconds: 1);
        Add("b", "2", seconds: 1);

        Assert.Equal("a/main", Showing());
        _clock.Pass(2);
        Assert.Equal("a/main", Showing());
        _clock.Pass(PresenceConveyor.MinDuration.TotalSeconds);
        Assert.Equal("b/main", Showing());
    }

    [Fact]
    public void The_slot_decides_the_activity_type_and_a_shared_client_id_goes_to_the_higher_slot()
    {
        Add("game", "1", "playing");
        Add("music", "1", "listening");
        Add("video", "2", "watching");

        var outputs = PresenceConveyor.ToActivities(_conveyor.Advance(_registry.Snapshot(), _policy, _clock.Now));

        Assert.Equal(2, outputs.Count);
        Assert.Equal("game/main", outputs["1"].AppId);
        Assert.Equal(0, outputs["1"].Activity["type"]!.GetValue<int>());
        Assert.Equal(3, outputs["2"].Activity["type"]!.GetValue<int>());
    }

    [Fact]
    public void The_user_can_override_the_time_and_turn_apps_off()
    {
        var config = new MemoryConfig();
        var policy = new ConfigPresencePolicy(config);
        config.Changed += key => policy.OnChanged(key);
        var app = Add("a", "1", seconds: 15);
        var plain = Add("b", "2");

        Assert.Equal(TimeSpan.FromSeconds(15), policy.DurationOf(app));
        Assert.Equal(TimeSpan.FromSeconds(20), policy.DurationOf(plain));

        policy.SetDuration("a/main", 45);
        config.Set(ConfigPresencePolicy.DefaultKey, 30d);
        Assert.Equal(TimeSpan.FromSeconds(45), policy.DurationOf(app));
        Assert.Equal(TimeSpan.FromSeconds(30), policy.DurationOf(plain));

        policy.SetDuration("a/main", 0);
        Assert.Equal(TimeSpan.FromSeconds(15), policy.DurationOf(app));

        policy.SetEnabled("a/main", false);
        Assert.False(policy.IsEnabled(app));
        Assert.Equal(["a/main"], config.Get<List<string>>(ConfigPresencePolicy.DisabledKey));
        policy.SetEnabled("a/main", true);
        Assert.True(policy.IsEnabled(app));
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 400; i++)
        {
            if (condition()) return;
            await Task.Delay(10);
        }

        Assert.Fail("Условие не выполнилось вовремя.");
    }

    [Fact]
    public async Task Each_app_gets_its_own_connection_and_nothing_is_sent_twice()
    {
        await using var discord = new DiscordTests.FakeDiscord();
        await using var sink = new DiscordPresenceSink(discord, _clock, 7, _ => { });

        await sink.ApplyAsync(new Dictionary<string, JsonObject> { ["1"] = Activity("game"), ["2"] = Activity("music") }, CancellationToken.None);
        _clock.Pass(10);
        await sink.ApplyAsync(new Dictionary<string, JsonObject> { ["1"] = Activity("game"), ["2"] = Activity("music") }, CancellationToken.None);

        Assert.Equal(2, discord.Connections);
        var sent = discord.Activities();
        Assert.Equal([("1", "game"), ("2", "music")], sent.Select(item => (item.ClientId, item.Activity!["details"]!.GetValue<string>())).Order());
        Assert.Equal("Показывается", sink.StatusOf("1"));
    }

    [Fact]
    public async Task An_app_that_leaves_the_queue_closes_its_connection()
    {
        await using var discord = new DiscordTests.FakeDiscord();
        await using var sink = new DiscordPresenceSink(discord, _clock, 7, _ => { });
        await sink.ApplyAsync(new Dictionary<string, JsonObject> { ["1"] = Activity("game") }, CancellationToken.None);
        await Until(() => discord.Open == 1);

        await sink.ApplyAsync(new Dictionary<string, JsonObject>(), CancellationToken.None);

        // Discord сам убирает активность закрытого соединения.
        await Until(() => discord.Open == 0);
    }

    [Fact]
    public async Task Fast_changes_wait_for_the_discord_rate_limit_and_only_the_last_one_goes_out()
    {
        await using var discord = new DiscordTests.FakeDiscord();
        await using var sink = new DiscordPresenceSink(discord, _clock, 7, _ => { });

        await sink.ApplyAsync(new Dictionary<string, JsonObject> { ["1"] = Activity("one") }, CancellationToken.None);
        _clock.Pass(1);
        await sink.ApplyAsync(new Dictionary<string, JsonObject> { ["1"] = Activity("two") }, CancellationToken.None);
        _clock.Pass(1);
        await sink.ApplyAsync(new Dictionary<string, JsonObject> { ["1"] = Activity("three") }, CancellationToken.None);
        Assert.Single(discord.Activities());

        _clock.Pass(DiscordPresenceSink.MinUpdateInterval.TotalSeconds);
        await sink.ApplyAsync(new Dictionary<string, JsonObject> { ["1"] = Activity("three") }, CancellationToken.None);

        Assert.Equal(["one", "three"], discord.Activities().Select(item => item.Activity!["details"]!.GetValue<string>()));
    }

    [Fact]
    public async Task A_refused_client_id_is_shown_and_retried_later()
    {
        await using var discord = new DiscordTests.FakeDiscord { RejectWith = "Invalid Client ID" };
        await using var sink = new DiscordPresenceSink(discord, _clock, 7, _ => { });

        await sink.ApplyAsync(new Dictionary<string, JsonObject> { ["1"] = Activity("x") }, CancellationToken.None);
        Assert.Equal("Invalid Client ID", sink.StatusOf("1"));

        discord.RejectWith = null;
        await sink.ApplyAsync(new Dictionary<string, JsonObject> { ["1"] = Activity("x") }, CancellationToken.None);
        Assert.Equal(1, discord.Connections);

        _clock.Pass(DiscordPresenceSink.RetryDelay.TotalSeconds);
        await sink.ApplyAsync(new Dictionary<string, JsonObject> { ["1"] = Activity("x") }, CancellationToken.None);
        Assert.Equal("Показывается", sink.StatusOf("1"));
    }

    [Fact]
    public async Task The_service_rotates_apps_in_discord_and_describes_the_queue()
    {
        await using var discord = new DiscordTests.FakeDiscord();
        var service = new PresenceService(_registry, _policy, new DiscordPresenceSink(discord, _clock, 7, _ => { }), _clock, () => true);
        var structural = 0;
        service.Changed += changed => structural += changed ? 1 : 0;
        Add("a", "1", seconds: 10, details: "first");
        Add("b", "2", seconds: 10, details: "second");

        await service.StepAsync(CancellationToken.None);
        var snapshot = service.Snapshot;
        Assert.Equal(["a/main"], snapshot.Apps.Where(app => app.Showing).Select(app => app.Id));
        var slot = snapshot.Slots.Single();
        Assert.Equal(("playing", "a/main", 10d), (slot.Slot, slot.Current, slot.RemainingSeconds!.Value));
        Assert.Equal(["b/main"], slot.Waiting);

        // Отсчёт идёт, но подписчикам об этом не сообщается.
        var before = structural;
        _clock.Pass(3);
        await service.StepAsync(CancellationToken.None);
        Assert.Equal(7, service.Snapshot.Slots.Single().RemainingSeconds);
        Assert.Equal(before, structural);

        _clock.Pass(7);
        await service.StepAsync(CancellationToken.None);
        Assert.Equal(["b/main"], service.Snapshot.Apps.Where(app => app.Showing).Select(app => app.Id));
        Assert.Equal(["1", "2"], discord.Activities().Select(item => item.ClientId));
        await Until(() => discord.Open == 1);
    }

    [Fact]
    public async Task Turning_presence_off_clears_discord()
    {
        await using var discord = new DiscordTests.FakeDiscord();
        var on = true;
        var service = new PresenceService(_registry, _policy, new DiscordPresenceSink(discord, _clock, 7, _ => { }), _clock, () => on);
        Add("a", "1");
        await service.StepAsync(CancellationToken.None);
        await Until(() => discord.Open == 1);

        on = false;
        await service.StepAsync(CancellationToken.None);

        await Until(() => discord.Open == 0);
        Assert.False(service.Snapshot.Enabled);
        Assert.Empty(service.Snapshot.Slots);
    }

    [Fact]
    public void Discord_status_builds_an_activity_from_its_settings()
    {
        var started = new DateTimeOffset(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);

        Assert.Null(StatusActivity.Build(new StatusOptions("1"), started));

        var activity = StatusActivity.Build(new StatusOptions("1", Details: "  QuantumHub ", State: "x", LargeImage: "logo", ShowElapsed: true), started)!;
        Assert.Equal("QuantumHub", activity["details"]!.GetValue<string>());
        Assert.Equal("x ", activity["state"]!.GetValue<string>());
        Assert.Equal("logo", activity["assets"]!["large_image"]!.GetValue<string>());
        Assert.Equal(started.ToUnixTimeSeconds(), activity["timestamps"]!["start"]!.GetValue<long>());

        var plain = StatusActivity.Build(new StatusOptions("1", State: new string('a', 200), ShowElapsed: false), started)!;
        Assert.Equal(128, plain["state"]!.GetValue<string>().Length);
        Assert.Null(plain["timestamps"]);
        Assert.Null(plain["assets"]);
    }
}
