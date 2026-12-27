// #<UNRV>
using QuantumHub.Plugin.Music;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Обложка приходит позже названия, и текст её не ждёт.</summary>
public sealed class TrackCoverTests
{
    private static readonly byte[] First = [1, 1, 1], Second = [2, 2, 2];
    private readonly ManualTime _time = new();
    private byte[]? _image;

    [Fact]
    public async Task A_late_cover_is_reported_once()
    {
        var cover = Create();
        Assert.False(await cover.UpdateAsync(Track("A")));
        Assert.True(cover.IsPending);

        _image = First;
        Assert.True(await cover.UpdateAsync(Track("A")));
        Assert.Equal(First, cover.Image);
        Assert.False(await cover.UpdateAsync(Track("A")));
    }

    [Fact]
    public async Task The_cover_of_the_previous_track_is_not_shown_for_the_new_one()
    {
        var cover = Create();
        _image = First;
        await cover.UpdateAsync(Track("A"));
        var id = cover.Id;

        // Плеер уже назвал новый трек, а картинку ещё не сменил.
        Assert.False(await cover.UpdateAsync(Track("B")));
        Assert.Null(cover.Image);

        _image = Second;
        Assert.True(await cover.UpdateAsync(Track("B")));
        Assert.Equal(Second, cover.Image);
        Assert.NotEqual(id, cover.Id);
    }

    [Fact]
    public async Task The_same_picture_is_accepted_at_once_in_an_album_and_later_elsewhere()
    {
        var cover = Create();
        _image = First;
        await cover.UpdateAsync(Track("A", "Album"));
        await cover.UpdateAsync(Track("B", "Album"));
        Assert.Equal(First, cover.Image);

        await cover.UpdateAsync(Track("C"));
        Assert.Null(cover.Image);
        _time.Now += TimeSpan.FromSeconds(4);
        Assert.True(await cover.UpdateAsync(Track("C")));
    }

    [Fact]
    public async Task A_track_without_a_cover_is_left_alone_after_a_while()
    {
        var cover = Create();
        await cover.UpdateAsync(Track("A"));
        _time.Now += TimeSpan.FromSeconds(11);

        _image = First;
        Assert.False(await cover.UpdateAsync(Track("A")));
        Assert.False(cover.IsPending);
        await cover.UpdateAsync(null);
        Assert.Null(cover.Image);
    }

    [Fact]
    public async Task A_slow_read_does_not_hold_the_text_and_calls_back()
    {
        var reading = new TaskCompletionSource<byte[]?>();
        var arrived = new TaskCompletionSource();
        var cover = new TrackCover(_ => reading.Task, arrived.SetResult, _time);

        Assert.False(await cover.UpdateAsync(Track("A")).WaitAsync(TimeSpan.FromSeconds(5)));
        reading.SetResult(First);
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(await cover.UpdateAsync(Track("A")));
    }

    private TrackCover Create() => new(_ => Task.FromResult(_image), () => { }, _time);

    private static MediaSession Track(string title, string album = "") => new("player", title, "Artist", album, PlaybackState.Playing, 0, 200, DateTimeOffset.UnixEpoch);
}
