// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Plugin.Waiter;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Waiter в демке Discord: на поддельном Discord Remote.</summary>
public sealed class WaiterStreamTests
{
    private const int Window = 7;

    private readonly List<string> _calls = [];
    private bool _inChannel = true;
    private bool _streaming;
    private int? _pid;
    private int _refuse;

    private WaiterStream Stream(Func<TimeSpan, CancellationToken, Task>? delay = null) => new(CallAsync, _ => { }, delay ?? ((_, _) => Task.CompletedTask));

    private Task<HubPayload> CallAsync(string method, HubPayload body)
    {
        if (method == "remote.state") return Task.FromResult(HubPayload.Json(new { channel = _inChannel ? new { id = "1" } : null, streaming = _streaming, streamPid = _pid }));
        _calls.Add(method + body.AsText());
        if (method == "stream.start" && _refuse-- > 0)
        {
            (_streaming, _pid) = (false, null);
            throw new HubCallException(StatusCode.FailedPrecondition, "no");
        }

        _streaming = method == "stream.start";
        _pid = !_streaming ? null : body.AsText().Contains(":7}") ? Window : 55;
        return Task.FromResult(HubPayload.Empty);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    public async Task Does_nothing_that_was_not_allowed(bool streaming, bool replace, bool start)
    {
        _streaming = streaming;
        var stream = Stream();
        await stream.Enter(Window, replace, start);
        await stream.LeaveAsync();
        Assert.Empty(_calls);
    }

    [Fact]
    public async Task Without_a_channel_nothing_starts()
    {
        _inChannel = false;
        await Stream().Enter(Window, true, true);
        Assert.Empty(_calls);
    }

    [Fact]
    public async Task A_game_comes_back_when_the_window_closes()
    {
        (_streaming, _pid) = (true, 55);
        var stream = Stream();
        await stream.Enter(Window, true, false);
        await stream.LeaveAsync();
        Assert.Equal(["""stream.start{"pid":7}""", """stream.start{"pid":55}"""], _calls);
    }

    [Fact]
    public async Task A_screen_cannot_come_back_so_the_stream_ends()
    {
        _streaming = true;
        var stream = Stream();
        await stream.Enter(Window, true, false);
        await stream.LeaveAsync();
        Assert.Equal(["""stream.start{"pid":7}""", "stream.stop"], _calls);
    }

    [Fact]
    public async Task Tries_again_while_discord_has_not_noticed_the_window()
    {
        _refuse = 2;
        await Stream().Enter(Window, false, true);
        Assert.Equal(3, _calls.Count);
        Assert.Equal(Window, _pid);
    }

    [Fact]
    public async Task A_stream_the_user_changed_is_left_alone()
    {
        var stream = Stream();
        await stream.Enter(Window, false, true);
        _pid = 99;
        await stream.LeaveAsync();
        Assert.Single(_calls);
    }

    [Fact]
    public async Task Closing_early_cancels_the_start()
    {
        var stream = Stream(Task.Delay);
        var entering = stream.Enter(Window, true, true);
        await stream.LeaveAsync();
        await entering;
        Assert.Empty(_calls);
    }
}
