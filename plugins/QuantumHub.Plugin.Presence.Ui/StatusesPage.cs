// #<UNRV>
using Microsoft.UI.Xaml;
using QuantumHub.Contracts.Ui;
using QuantumHub.Ui.Contracts;

namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Вкладка «Статусы»: какие бывают статусы и когда они показываются.</summary>
public sealed class StatusesPage : INativePluginPage
{
    /// <inheritdoc/>
    public string Title => Loc.T("Статусы", "Statuses");

    /// <inheritdoc/>
    public string Icon => "E8FD";

    /// <inheritdoc/>
    public FrameworkElement CreateView(IPluginUiHost host) => new StatusesView(host).View;
}
