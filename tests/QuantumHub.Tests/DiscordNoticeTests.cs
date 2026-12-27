using QuantumHub.Plugin.Discord;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Когда ядро Discord сообщает человеку о связи: один раз на весь Discord и только о том, что случилось само.</summary>
public class DiscordNoticeTests
{
    [Fact]
    public void Discord_running_before_the_hub_is_not_news()
    {
        var watch = new ConnectionWatch();

        Assert.Equal(ConnectionChange.None, watch.Observe("remote", true, true));
    }

    [Fact]
    public void Discord_appearing_and_closing_is_reported_once_for_all_apps()
    {
        var watch = new ConnectionWatch();
        watch.Observe("remote", false, true);
        watch.Observe("status", false, true);

        Assert.Equal(ConnectionChange.Connected, watch.Observe("remote", true, true));
        Assert.Equal(ConnectionChange.None, watch.Observe("status", true, true));

        Assert.Equal(ConnectionChange.None, watch.Observe("remote", false, true));
        Assert.Equal(ConnectionChange.Disconnected, watch.Observe("status", false, true));
        Assert.Equal(ConnectionChange.None, watch.Observe("status", false, true));
    }

    [Fact]
    public void Turning_the_apps_off_is_not_a_lost_connection()
    {
        var watch = new ConnectionWatch();
        watch.Observe("remote", false, true);
        watch.Observe("remote", true, true);

        Assert.Equal(ConnectionChange.None, watch.Observe("remote", false, false));
    }

    [Fact]
    public void A_closed_app_is_forgotten_silently()
    {
        var watch = new ConnectionWatch();
        watch.Observe("remote", false, true);
        watch.Observe("remote", true, true);

        watch.Forget("remote");

        Assert.Equal(ConnectionChange.None, watch.Observe("status", false, true));
        Assert.Equal(ConnectionChange.Connected, watch.Observe("status", true, true));
    }
}
