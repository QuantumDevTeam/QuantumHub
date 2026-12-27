using QuantumHub.Plugin.Activity;
using QuantumHub.Plugin.SystemSpecs;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Логика наблюдения за активностью и подсчёта загрузки.</summary>
public class ActivityTests
{
    [Fact]
    public void Reports_start_and_exit_of_watched_processes_only()
    {
        var watcher = new ProcessWatcher();
        watcher.Watch(["VRChat"]);

        Assert.Equal([new ProcessChange("VRChat", true)], watcher.Poll(_ => true));
        Assert.Empty(watcher.Poll(_ => true));
        Assert.Equal([new ProcessChange("VRChat", false)], watcher.Poll(_ => false));
    }

    [Fact]
    public void Watching_twice_keeps_the_known_state()
    {
        var watcher = new ProcessWatcher();
        watcher.Watch(["VRChat"]);
        watcher.Poll(_ => true);

        watcher.Watch(["vrchat"]);

        Assert.Empty(watcher.Poll(_ => true));
    }

    [Fact]
    public void Reports_going_idle_and_coming_back_once()
    {
        var tracker = new IdleTracker();

        Assert.False(tracker.Update(false));
        Assert.True(tracker.Update(true));
        Assert.False(tracker.Update(true));
        Assert.True(tracker.Update(false));
    }

    // #<UNRV>
    [Theory]
    [InlineData(299, false, false)]
    [InlineData(300, false, true)]
    [InlineData(3000, true, false)]
    public void Nobody_is_away_in_vr_or_before_the_time_is_up(int idle, bool vr, bool away) =>
        Assert.Equal(away, IdleTracker.IsAway(TimeSpan.FromSeconds(idle), TimeSpan.FromMinutes(5), vr));

    // #<UNRV>
    [Fact]
    public void Reports_the_first_new_title_at_once_and_holds_back_the_next()
    {
        var tracker = new TitleTracker(TimeSpan.FromMilliseconds(500));
        tracker.Reset("a");

        Assert.Null(tracker.Check("a", TimeSpan.Zero));
        Assert.Equal(TimeSpan.Zero, tracker.Check("b", TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromMilliseconds(400), tracker.Check("c", TimeSpan.FromMilliseconds(100)));
        Assert.Equal(TimeSpan.Zero, tracker.Check("c", TimeSpan.FromMilliseconds(500)));
    }

    // #<UNRV>
    [Fact]
    public void A_title_that_came_back_is_not_reported()
    {
        var tracker = new TitleTracker(TimeSpan.FromMilliseconds(500));
        tracker.Reset("a");
        tracker.Check("b", TimeSpan.Zero);

        Assert.NotNull(tracker.Check("c", TimeSpan.FromMilliseconds(100)));
        Assert.Null(tracker.Check("b", TimeSpan.FromMilliseconds(600)));
    }

    // #<UNRV>
    [Fact]
    public void Another_window_does_not_wait_for_the_pause_of_the_previous_one()
    {
        var tracker = new TitleTracker(TimeSpan.FromMilliseconds(500));
        tracker.Reset("a");
        tracker.Check("b", TimeSpan.Zero);

        tracker.Reset("other");

        Assert.Equal(TimeSpan.Zero, tracker.Check("new", TimeSpan.FromMilliseconds(10)));
    }

    [Theory]
    [InlineData(75ul, 100ul, 25)]
    [InlineData(100ul, 100ul, 0)]
    [InlineData(0ul, 100ul, 100)]
    [InlineData(0ul, 0ul, 0)]
    [InlineData(150ul, 100ul, 0)]
    public void Cpu_load_comes_from_idle_and_total_deltas(ulong idle, ulong total, double expected) =>
        Assert.Equal(expected, CpuLoad.Percent(idle, total));
}
