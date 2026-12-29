// #<UNRV>
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Plugin.Waiter;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Состояние окна Waiter и его методы в настоящем хабе. Без папки companion окно не появляется.</summary>
public sealed class WaiterTests
{
    private static readonly WaiterWindowOptions Options = new(true, true, true, true, false, string.Empty);

    [Fact]
    public void A_new_text_keeps_the_timer_and_goes_to_the_history()
    {
        var state = new WaiterState();
        state.Show("ем", 1000);
        state.Show(" сплю ", 2000);
        state.Show("сплю", 3000);

        var snapshot = state.Snapshot(Options);
        Assert.Equal((true, "сплю", 1000L), (snapshot.Visible, snapshot.Text, snapshot.SinceUnixMs));
        Assert.Equal([new WaiterEntry(1000, "ем")], snapshot.History);
    }

    [Fact]
    public void Closing_starts_over()
    {
        var state = new WaiterState();
        state.Show("a", 1000);
        state.Show("b", 2000);
        state.Hide();
        Assert.False(state.NeedsWindow);

        state.Show("c", 5000);
        Assert.Equal(5000, state.Snapshot(Options).SinceUnixMs);
        Assert.Empty(state.Snapshot(Options).History);
    }

    [Fact]
    public void Asking_ends_with_a_text_or_a_cancel()
    {
        var state = new WaiterState();
        state.Ask();
        var first = state.Snapshot(Options).Asking;
        state.Ask();
        Assert.NotEqual(first, state.Snapshot(Options).Asking);
        Assert.False(state.Show("  ", 1));
        Assert.True(state.NeedsWindow);
        state.Cancel();
        Assert.False(state.NeedsWindow);

        state.Ask();
        state.Show("a", 1);
        Assert.Equal(0, state.Snapshot(Options).Asking);
    }

    [Fact]
    public async Task The_methods_work_through_the_hub()
    {
        await using var hub = await TestHub.StartAsync(0, TestHub.Waiter);
        await using var client = await hub.ConnectAsync();

        await client.CallAsync(TestHub.Waiter, "waiter.show", HubPayload.Text("сплю"));
        var shown = (await client.CallAsync(TestHub.Waiter, "waiter.get")).AsJson<WaiterSnapshot>()!;
        Assert.Equal((true, "сплю"), (shown.Visible, shown.Text));
        Assert.True(shown.Window is { Clock: true, Elapsed: true, Text: true, History: true, Topmost: false });

        await client.CallAsync(TestHub.Waiter, "waiter.hide");
        Assert.False((await client.CallAsync(TestHub.Waiter, "waiter.get")).AsJson<WaiterSnapshot>()!.Visible);
    }

    [Fact]
    public async Task The_tray_button_asks_for_a_text()
    {
        await using var hub = await TestHub.StartAsync(0, TestHub.Waiter);
        await using var client = await hub.ConnectAsync();

        await client.CallAsync("hub", "hub.tray.run", HubPayload.Proto(new TrayRunRequest { PluginId = TestHub.Waiter, ItemId = "ask", EntryId = "ask" }));

        // Нажатие плагин обрабатывает уже после ответа хаба.
        var asking = 0;
        for (var i = 0; i < 40 && asking == 0; i++)
        {
            await Task.Delay(50);
            asking = (await client.CallAsync(TestHub.Waiter, "waiter.get")).AsJson<WaiterSnapshot>()!.Asking;
        }

        Assert.NotEqual(0, asking);
    }
}
