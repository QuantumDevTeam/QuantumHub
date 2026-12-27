// #<UNRV>
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Ui;
using QuantumHub.Ui.Contracts;

namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Карточка с выключателями ручных статусов. Пока их нет, её не видно.</summary>
internal sealed class ManualStatuses
{
    private readonly IPluginUiHost _host;
    private readonly Action<string> _showError;
    private readonly StackPanel _rows = new() { Spacing = 4 };
    private List<ManualStatus> _shown = [];

    /// <summary>Создаёт карточку.</summary>
    /// <param name="host">Связь с GUI и хабом.</param>
    /// <param name="showError">Показывает ошибку на странице.</param>
    public ManualStatuses(IPluginUiHost host, Action<string> showError)
    {
        _host = host;
        _showError = showError;
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new TextBlock { Text = Loc.T("Включить вручную", "Turn on by hand"), FontWeight = FontWeights.SemiBold });
        content.Children.Add(_rows);
        View = PresenceUi.Card(content);
        View.Visibility = Visibility.Collapsed;
    }

    /// <summary>Элемент для страницы.</summary>
    public FrameworkElement View { get; }

    /// <summary>Перечитывает ручные статусы.</summary>
    public async Task RefreshAsync()
    {
        try
        {
            var statuses = (await _host.Bus.CallAsync(_host.PluginId, "manual.get")).AsJson<List<ManualStatus>>() ?? [];
            if (statuses.SequenceEqual(_shown)) return;
            Show(statuses);
        }
        catch (HubCallException ex)
        {
            _showError(ex.Message);
        }
    }

    private void Show(List<ManualStatus> statuses)
    {
        _shown = statuses;
        View.Visibility = statuses.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _rows.Children.Clear();
        foreach (var status in statuses)
        {
            var toggle = new ToggleSwitch { IsOn = status.Active, OnContent = status.Label, OffContent = status.Label };
            PresenceUi.Name(toggle, status.Label, tooltip: false);
            toggle.Toggled += (_, _) => _ = SetAsync(status.Id, toggle.IsOn);
            _rows.Children.Add(toggle);
        }
    }

    private async Task SetAsync(string id, bool active)
    {
        try
        {
            await _host.Bus.CallAsync(_host.PluginId, "manual.set", HubPayload.Json(new { id, active }));
        }
        catch (HubCallException ex)
        {
            _showError(ex.Message);
            // Выключатель должен показывать то, что есть на самом деле.
            _shown = [];
        }

        await RefreshAsync();
    }
}
