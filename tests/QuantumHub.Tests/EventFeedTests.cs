// #<UNRV>
using QuantumHub.Mobile.App;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Лента событий в приложении на телефоне.</summary>
public sealed class EventFeedTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"feed-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void New_events_come_first_and_survive_a_restart()
    {
        var feed = new EventFeed(_path);
        feed.Add(new FeedEntry(Now, "One", "text"));
        feed.Add(new FeedEntry(Now.AddMinutes(1), "Two"));

        Assert.Equal([new FeedEntry(Now.AddMinutes(1), "Two"), new FeedEntry(Now, "One", "text")], new EventFeed(_path).Entries);
    }

    [Fact]
    public void A_repeated_event_only_moves_its_time()
    {
        var feed = new EventFeed(_path);
        for (var i = 0; i < 5; i++) feed.Add(new FeedEntry(Now.AddMinutes(i), "The PC does not answer"));

        Assert.Equal(Now.AddMinutes(4), Assert.Single(feed.Entries).At);
    }

    [Fact]
    public void A_notice_with_the_same_key_replaces_the_old_one()
    {
        var feed = new EventFeed(_path);
        feed.Add(new FeedEntry(Now, "Building", Key: "a|build"));
        feed.Add(new FeedEntry(Now, "Other"));
        feed.Add(new FeedEntry(Now, "Built", Key: "a|build"));

        Assert.Equal(["Built", "Other"], feed.Entries.Select(entry => entry.Title));
    }

    [Fact]
    public void Old_events_are_forgotten()
    {
        var feed = new EventFeed(_path);
        for (var i = 0; i < EventFeed.Limit + 5; i++) feed.Add(new FeedEntry(Now, $"{i}"));

        Assert.Equal((EventFeed.Limit, "104"), (feed.Entries.Count, feed.Entries[0].Title));
        feed.Clear();
        Assert.Empty(new EventFeed(_path).Entries);
    }

    [Fact]
    public void A_broken_file_starts_a_new_feed()
    {
        File.WriteAllText(_path, "{ oops");

        Assert.Empty(new EventFeed(_path).Entries);
    }
}
