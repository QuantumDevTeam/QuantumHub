using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Ui;
using QuantumHub.Ui.Contracts;

namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Быстрый взгляд: что показано сейчас, как давно и что менялось последним.</summary>
public sealed class PresenceDashboardPage : INativePluginPage
{
    /// <inheritdoc/>
    public string Title => Loc.T("Состояние", "Status");

    /// <inheritdoc/>
    public string Icon => "E7F4";

    /// <inheritdoc/>
    public FrameworkElement CreateView(IPluginUiHost host)
    {
        var root = new StackPanel { Spacing = 12, Padding = new Thickness(20) };
        var preview = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var since = new TextBlock
        {
            FontSize = 12.5,
            Foreground = PresenceUi.Resource("TextFillColorSecondaryBrush"),
        };
        var toggle = new ToggleSwitch
        {
            Header = Loc.T("Показывать статусы", "Show statuses"),
            IsOn = true,
        };
        var history = new StackPanel { Spacing = 6 };
        var error = new InfoBar { IsOpen = false, Severity = InfoBarSeverity.Error };

        root.Children.Add(new TextBlock
        {
            Text = Loc.T("Состояние", "Status"),
            FontSize = 24,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        root.Children.Add(error);

        var previewCard = new StackPanel { Spacing = 8 };
        previewCard.Children.Add(new TextBlock
        {
            Text = Loc.T("Сейчас", "Now"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        previewCard.Children.Add(preview);
        previewCard.Children.Add(since);
        previewCard.Children.Add(toggle);
        root.Children.Add(PresenceUi.Card(previewCard));

        var manual = new ManualStatuses(host, ShowError);
        root.Children.Add(manual.View);

        var historyCard = new StackPanel { Spacing = 8 };
        historyCard.Children.Add(new TextBlock
        {
            Text = Loc.T("Последние изменения", "Recent changes"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        historyCard.Children.Add(history);
        root.Children.Add(PresenceUi.Card(historyCard));

        var loaded = false;
        PresenceSnapshot? snapshot = null;
        IDisposable? subscription = null;
        DispatcherQueueTimer? timer = null;
        var changingEnabled = false;

        void ShowError(string message)
        {
            error.Message = message;
            error.IsOpen = true;
        }

        void UpdateSince()
        {
            if (snapshot?.Primary is not { } primary)
            {
                since.Text = snapshot is { Enabled: false }
                    ? Loc.T("Статусы выключены", "Statuses are off")
                    : string.Empty;
                return;
            }

            since.Text = $"{StatusText.Elapsed(DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(primary.SinceUnixMs))} · {primary.Label}";
        }

        async Task LoadHistoryAsync()
        {
            try
            {
                var items = (await host.Bus.CallAsync(host.PluginId, "history.get"))
                    .AsJson<List<PresenceChange>>() ?? [];

                history.Children.Clear();
                if (items.Count == 0)
                {
                    history.Children.Add(new TextBlock
                    {
                        Text = Loc.T("Пока нечего показывать.", "Nothing yet."),
                        Foreground = PresenceUi.Resource("TextFillColorSecondaryBrush"),
                    });
                    return;
                }

                foreach (var item in items)
                {
                    var time = new TextBlock
                    {
                        Text = DateTimeOffset.FromUnixTimeMilliseconds(item.UnixMs).ToLocalTime().ToString("HH:mm"),
                        Foreground = PresenceUi.Resource("TextFillColorSecondaryBrush"),
                    };
                    var label = new TextBlock
                    {
                        Text = item.Label ?? "—",
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    };
                    var row = new Grid { ColumnSpacing = 12 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    Grid.SetColumn(label, 1);
                    row.Children.Add(time);
                    row.Children.Add(label);
                    history.Children.Add(row);
                }
            }
            catch (HubCallException ex)
            {
                ShowError(ex.Message);
            }
        }

        void Apply(PresenceSnapshot next)
        {
            snapshot = next;
            changingEnabled = true;
            toggle.IsOn = next.Enabled;
            changingEnabled = false;

            preview.Children.Clear();
            var items = new List<PresenceItem>(next.Badges);
            if (next.Primary is { } primary) items.Add(primary);

            if (!next.Enabled)
            {
                preview.Children.Add(new TextBlock
                {
                    Text = Loc.T("Статусы выключены", "Statuses are off"),
                    Foreground = PresenceUi.Resource("TextFillColorSecondaryBrush"),
                });
            }
            else if (items.Count == 0)
            {
                preview.Children.Add(new TextBlock
                {
                    Text = Loc.T("Нет статуса", "No status"),
                    Foreground = PresenceUi.Resource("TextFillColorSecondaryBrush"),
                });
            }
            else
            {
                foreach (var item in items) preview.Children.Add(PresenceUi.Pill(item.Label, item.Color));
            }

            UpdateSince();
        }

        root.Loaded += async (_, _) =>
        {
            loaded = true;
            subscription = await host.Bus.SubscribeAsync("presence.changed", e =>
            {
                if (e.Payload.AsJson<PresenceSnapshot>() is not { } next) return;
                host.Dispatcher.TryEnqueue(() =>
                {
                    if (!loaded) return;
                    Apply(next);
                    _ = LoadHistoryAsync();
                    _ = manual.RefreshAsync();
                });
            });

            timer = host.Dispatcher.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.IsRepeating = true;
            timer.Tick += (_, _) =>
            {
                if (loaded) UpdateSince();
            };
            timer.Start();

            try
            {
                var current = (await host.Bus.CallAsync("cap:user.presence", "presence.get"))
                    .AsJson<PresenceSnapshot>();
                if (current is not null) Apply(current);
            }
            catch (HubCallException ex)
            {
                ShowError(ex.Message);
            }

            await LoadHistoryAsync();
            await manual.RefreshAsync();
        };

        root.Unloaded += (_, _) =>
        {
            loaded = false;
            subscription?.Dispose();
            subscription = null;
            timer?.Stop();
            timer = null;
        };

        toggle.Toggled += async (_, _) =>
        {
            if (changingEnabled) return;
            var enabled = toggle.IsOn;
            try
            {
                await host.Bus.CallAsync(host.PluginId, "enabled.set", HubPayload.Json(new { enabled }));
            }
            catch (HubCallException ex)
            {
                changingEnabled = true;
                toggle.IsOn = !enabled;
                changingEnabled = false;
                ShowError(ex.Message);
            }
        };

        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
