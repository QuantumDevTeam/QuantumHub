// #<UNRV>
using System.ComponentModel;
using QuantumHub.Contracts.Links;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;
using QuantumHub.Plugin.Mobile;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Ссылки, нажатые на телефоне. Настоящие ссылки здесь никто не открывает.</summary>
public sealed class PhoneLinkTests
{
    private readonly List<string> _opened = [];

    private PhoneLinks Links => new(new SilentLogger(), _opened.Add);

    [Theory]
    [InlineData("quantumhub:", "quantumhub://open")]
    [InlineData("QUANTUMHUB://settings/#x", "quantumhub://settings")]
    [InlineData("quantumhub://plugin/qh.music", "quantumhub://plugin/qh.music")]
    [InlineData("quantumhub://run/qh.discord.remote/deafen?state=on", "quantumhub://run/qh.discord.remote/deafen?state=on")]
    public void A_hub_link_opens_on_the_pc(string text, string expected)
    {
        Links.Open(text);

        Assert.Equal([expected], _opened);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://example.com")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData("quantumhub://install/evil")]
    [InlineData("quantumhub://plugin/x\" --minimized")]
    public void Anything_else_is_refused(string? text)
    {
        Assert.Equal(LinkStatus.LinkInvalid, Assert.Throws<LinkException>(() => Links.Open(text)).Status);
        Assert.Empty(_opened);
    }

    [Fact]
    public void Quotes_from_the_phone_cannot_reach_the_command_line()
    {
        Links.Open("quantumhub://run/qh.sample.uuid/submit?value=\" --instance other");

        Assert.DoesNotContain('"', Assert.Single(_opened));
        Assert.DoesNotContain(' ', _opened[0]);
        Assert.True(HubLink.TryParse(_opened[0], out var link));
        Assert.Equal("\" --instance other", link.Params["value"]);
    }

    [Fact]
    public void The_phone_learns_that_the_pc_failed()
    {
        var links = new PhoneLinks(new SilentLogger(), _ => throw new Win32Exception(1155));

        Assert.Equal(LinkStatus.LinkError, Assert.Throws<LinkException>(() => links.Open("quantumhub://open")).Status);
    }

    private sealed class SilentLogger : IPluginLogger
    {
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Warning(string message) { }
        public void Error(string message, Exception? exception = null) { }
    }

    [Theory]
    [InlineData("quantumhub://settings", "quantumhub://settings")]
    [InlineData("Нажми (quantumhub://plugin/qh.music), там плеер", "quantumhub://plugin/qh.music")]
    [InlineData("вот: QuantumHub://run/a/b?x=1&y=2.\nquantumhub://open", "QuantumHub://run/a/b?x=1&y=2")]
    [InlineData("https://example.com/quantumhub", null)]
    [InlineData("myquantumhub://open", null)]
    [InlineData(null, null)]
    public void Only_the_link_is_taken_from_shared_text(string? text, string? expected) => Assert.Equal(expected, HubLinkText.Find(text));
}
