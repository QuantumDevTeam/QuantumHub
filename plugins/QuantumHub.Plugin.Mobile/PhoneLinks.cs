// #<UNRV>
using System.ComponentModel;
using System.Diagnostics;
using QuantumHub.Contracts.Links;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Ui;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;

namespace QuantumHub.Plugin.Mobile;

/// <summary>
/// Ссылки quantumhub://, нажатые на телефоне. ПК открывает их так же, как нажатые на нём самом: про новое действие спросит окно, а
/// запрет в настройках действует и здесь.
/// </summary>
/// <param name="logger">Лог.</param>
/// <param name="open">Чем открыть ссылку. Без него — Windows.</param>
public sealed class PhoneLinks(IPluginLogger logger, Action<string>? open = null)
{
    private readonly Action<string> _open = open ?? OpenInWindows;

    /// <summary>Просьбы телефона.</summary>
    /// <param name="link">Соединение.</param>
    public void Configure(LinkConnection link) => link.Handle("links.open", (request, _) =>
    {
        Open(request.Payload.AsJson<LinkRequest>()?.Url);
        return ValueTask.FromResult(LinkPayload.Empty);
    });

    /// <summary>Открывает ссылку на ПК.</summary>
    /// <param name="text">Текст с телефона. Его мог составить любой сайт, поэтому проходит только ссылка хаба, собранная заново.</param>
    /// <exception cref="LinkException">Это не ссылка хаба, или Windows не знает, чем её открыть.</exception>
    public void Open(string? text)
    {
        if (!HubLink.TryParse(text, out var link))
            throw new LinkException(LinkStatus.LinkInvalid, Loc.T("QuantumHub не знает такой ссылки.", "QuantumHub does not know this link."));

        var url = link.ToLink();
        logger.Info(Loc.T($"Ссылка с телефона: {url}", $"A link from the phone: {url}"));
        try
        {
            _open(url);
        }
        catch (Win32Exception ex)
        {
            throw new LinkException(LinkStatus.LinkError, Loc.T($"ПК не открыл ссылку: {ex.Message}", $"The PC could not open the link: {ex.Message}"));
        }
    }

    private static void OpenInWindows(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    private sealed record LinkRequest(string? Url);
}
