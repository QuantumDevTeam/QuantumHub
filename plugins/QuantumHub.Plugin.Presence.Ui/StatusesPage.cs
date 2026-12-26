using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Ui;
using QuantumHub.Ui.Contracts;

namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Редактор статусов: список с приоритетом, раскрывающиеся условия и цвета.</summary>
public sealed class StatusesPage : INativePluginPage
{
    /// <inheritdoc/>
    public string Title => Loc.T("Статусы", "Statuses");

    /// <inheritdoc/>
    public string Icon => "E8FD";

    /// <inheritdoc/>
    public FrameworkElement CreateView(IPluginUiHost host)
    {
        var list = new ListView
        {
            CanReorderItems = true,
            AllowDrop = true,
            ReorderMode = ListViewReorderMode.Enabled,
            SelectionMode = ListViewSelectionMode.None,
            Padding = new Thickness(20, 0, 20, 20),
        };
        var error = new InfoBar { IsOpen = false, Severity = InfoBarSeverity.Error };
        var add = new Button { Content = Loc.T("Добавить статус", "Add status") };

        var header = new StackPanel { Spacing = 8, Padding = new Thickness(20, 20, 20, 8) };
        var titleRow = new Grid { ColumnSpacing = 12 };
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(new TextBlock
        {
            Text = Loc.T("Статусы", "Statuses"),
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
        });
        Grid.SetColumn(add, 1);
        titleRow.Children.Add(add);
        header.Children.Add(titleRow);
        header.Children.Add(new TextBlock
        {
            Text = Loc.T("Порядок в списке — приоритет. Верхний статус главный, бейджи показываются рядом.",
                "List order is priority. The top status is primary, badges show next to it."),
            TextWrapping = TextWrapping.Wrap,
            Foreground = PresenceUi.Resource("TextFillColorSecondaryBrush"),
        });
        header.Children.Add(error);
        list.Header = header;

        var drafts = new List<StatusDraft>();
        var loaded = false;
        var saving = false;
        var pendingSave = false;
        DispatcherQueueTimer? saveTimer = null;

        void ShowError(string message)
        {
            error.Message = message;
            error.IsOpen = true;
        }

        void ScheduleSave()
        {
            if (!loaded || saveTimer is null) return;
            saveTimer.Stop();
            saveTimer.Start();
        }

        async Task SaveAsync()
        {
            if (!loaded) return;
            if (saving)
            {
                pendingSave = true;
                return;
            }

            saving = true;
            try
            {
                var definitions = drafts.Select(draft => draft.ToDefinition()).ToList();
                await host.Bus.CallAsync(host.PluginId, "statuses.set", HubPayload.Json(definitions));
                error.IsOpen = false;
            }
            catch (HubCallException ex)
            {
                ShowError(ex.Message);
            }
            finally
            {
                saving = false;
                if (pendingSave)
                {
                    pendingSave = false;
                    ScheduleSave();
                }
            }
        }

        ListViewItem BuildItem(StatusDraft draft)
        {
            var item = new ListViewItem
            {
                Tag = draft,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 0, 0, 8),
            };

            var dot = new Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock { FontWeight = FontWeights.SemiBold };
            var summary = new TextBlock
            {
                FontSize = 12,
                Foreground = PresenceUi.Resource("TextFillColorSecondaryBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var texts = new StackPanel { Spacing = 2 };
            texts.Children.Add(label);
            texts.Children.Add(summary);
            var headerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            headerRow.Children.Add(dot);
            headerRow.Children.Add(texts);

            draft.HeaderDot = dot;
            draft.HeaderLabel = label;
            draft.HeaderSummary = summary;

            var editor = new StackPanel { Spacing = 12, Padding = new Thickness(0, 8, 0, 0) };

            void RebuildEditor()
            {
                editor.Children.Clear();

                var labelBox = new TextBox
                {
                    Header = Loc.T("Текст", "Label"),
                    Text = draft.Label,
                    PlaceholderText = Loc.T("Как показывать", "How it looks"),
                };
                labelBox.TextChanged += (_, _) =>
                {
                    draft.Label = labelBox.Text;
                    draft.RefreshHeader();
                    ScheduleSave();
                };
                editor.Children.Add(labelBox);

                var appearance = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
                appearance.Children.Add(ColorBox(draft, () =>
                {
                    draft.RefreshHeader();
                    ScheduleSave();
                }));
                var enabled = new ToggleSwitch
                {
                    Header = Loc.T("Включён", "Enabled"),
                    IsOn = draft.Enabled,
                };
                enabled.Toggled += (_, _) =>
                {
                    draft.Enabled = enabled.IsOn;
                    draft.RefreshHeader();
                    ScheduleSave();
                };
                appearance.Children.Add(enabled);
                editor.Children.Add(appearance);

                var options = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
                var badge = new CheckBox
                {
                    Content = Loc.T("Бейдж рядом с главным", "Show as a badge"),
                    IsChecked = draft.Badge,
                };
                badge.Click += (_, _) =>
                {
                    draft.Badge = badge.IsChecked == true;
                    draft.RefreshHeader();
                    ScheduleSave();
                };
                options.Children.Add(badge);

                var hold = new NumberBox
                {
                    Header = Loc.T("Держать после, сек", "Hold after, sec"),
                    Value = draft.HoldSeconds,
                    Minimum = 0,
                    Maximum = 86_400,
                    SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                    Width = 170,
                };
                hold.ValueChanged += (_, e) =>
                {
                    if (double.IsNaN(e.NewValue)) return;
                    draft.HoldSeconds = (int)Math.Round(e.NewValue);
                    ScheduleSave();
                };
                options.Children.Add(hold);
                editor.Children.Add(options);

                var match = new ComboBox
                {
                    Header = Loc.T("Условия", "Conditions"),
                    Width = 190,
                };
                match.Items.Add(new ComboBoxItem { Content = Loc.T("Все", "All"), Tag = "all" });
                match.Items.Add(new ComboBoxItem { Content = Loc.T("Хотя бы одно", "Any"), Tag = "any" });
                match.SelectedIndex = draft.Match == "any" ? 1 : 0;
                match.SelectionChanged += (_, _) =>
                {
                    if (match.SelectedItem is ComboBoxItem { Tag: string value })
                    {
                        draft.Match = value;
                        draft.RefreshHeader();
                        ScheduleSave();
                    }
                };
                editor.Children.Add(match);

                var conditionsBlock = new StackPanel { Spacing = 8 };
                conditionsBlock.Children.Add(new TextBlock
                {
                    Text = Loc.T("Условия появления", "Appearance conditions"),
                    FontWeight = FontWeights.SemiBold,
                });

                foreach (var condition in draft.Conditions)
                {
                    conditionsBlock.Children.Add(ConditionEditor(condition, () =>
                    {
                        draft.RefreshHeader();
                        ScheduleSave();
                    }, () =>
                    {
                        draft.Conditions.Remove(condition);
                        RebuildEditor();
                        ScheduleSave();
                    }));
                }

                var addCondition = new Button { Content = Loc.T("Добавить условие", "Add condition") };
                addCondition.Click += (_, _) =>
                {
                    draft.Conditions.Add(new ConditionDraft());
                    RebuildEditor();
                    draft.RefreshHeader();
                    ScheduleSave();
                };
                conditionsBlock.Children.Add(addCondition);
                editor.Children.Add(conditionsBlock);

                var delete = new Button { Content = Loc.T("Удалить статус", "Delete status") };
                delete.Click += (_, _) =>
                {
                    drafts.Remove(draft);
                    var found = list.Items.Cast<ListViewItem>().FirstOrDefault(row => ReferenceEquals(row.Tag, draft));
                    if (found is not null) list.Items.Remove(found);
                    ScheduleSave();
                };
                editor.Children.Add(delete);
            }

            draft.RefreshHeader = () =>
            {
                dot.Fill = PresenceUi.Brush(draft.Color);
                label.Text = string.IsNullOrWhiteSpace(draft.Label) ? "Без названия" : draft.Label;
                summary.Text = (draft.Enabled ? string.Empty : "выключен · ")
                               + (draft.Badge ? "бейдж · " : string.Empty)
                               + Describe(draft);
            };
            draft.RefreshHeader();
            RebuildEditor();

            var expander = new Expander
            {
                Header = headerRow,
                Content = editor,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            item.Content = new Border
            {
                Child = expander,
                Background = PresenceUi.Resource("CardBackgroundFillColorDefaultBrush"),
                BorderBrush = PresenceUi.Resource("ControlStrokeColorDefaultBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(4),
            };
            return item;
        }

        FrameworkElement ConditionEditor(ConditionDraft condition, Action changed, Action remove)
        {
            var root = new StackPanel { Spacing = 6 };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

            var kind = new ComboBox { Width = 170 };
            var kinds = new[]
            {
                ("volume", "Громкость", "Volume"),
                ("sound", "Звук", "Sound"),
                ("process", "Окно", "Window"),
                ("idle", "Простой", "Idle"),
                ("vr", "VR", "VR"),
            };
            foreach (var (key, ru, en) in kinds)
                kind.Items.Add(new ComboBoxItem { Content = Loc.T(ru, en), Tag = key });
            kind.SelectedIndex = Array.IndexOf(kinds.Select(k => k.Item1).ToArray(), condition.Kind);

            var parameters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var negate = new CheckBox { Content = Loc.T("Наоборот", "Not"), IsChecked = condition.Negate };
            negate.Click += (_, _) =>
            {
                condition.Negate = negate.IsChecked == true;
                changed();
            };

            var forSeconds = new NumberBox
            {
                Header = Loc.T("Держать, сек", "For, sec"),
                Value = condition.ForSeconds ?? double.NaN,
                Minimum = 0,
                Maximum = 86_400,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                Width = 150,
            };
            forSeconds.ValueChanged += (_, e) =>
            {
                condition.ForSeconds = double.IsNaN(e.NewValue) ? null : (int)Math.Round(e.NewValue);
                changed();
            };

            var removeButton = new Button { Content = "✕" };
            removeButton.Click += (_, _) => remove();

            void Fill()
            {
                parameters.Children.Clear();
                switch (condition.Kind)
                {
                    case "volume":
                        var volume = new NumberBox
                        {
                            Header = Loc.T("Громкость, %", "Volume, %"),
                            Value = condition.Number ?? 30,
                            Minimum = 0,
                            Maximum = 100,
                            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                            Width = 150,
                        };
                        volume.ValueChanged += (_, e) =>
                        {
                            if (double.IsNaN(e.NewValue)) return;
                            condition.Number = e.NewValue;
                            changed();
                        };
                        parameters.Children.Add(volume);
                        break;

                    case "process":
                        var processes = new TextBox
                        {
                            Header = Loc.T("Процессы", "Processes"),
                            Text = string.Join(", ", condition.Processes),
                            PlaceholderText = "rider64, code, devenv",
                            Width = 280,
                        };
                        processes.TextChanged += (_, _) =>
                        {
                            condition.Processes = processes.Text
                                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                .ToList();
                            changed();
                        };
                        parameters.Children.Add(processes);
                        break;

                    case "idle":
                        var idle = new NumberBox
                        {
                            Header = Loc.T("Простой, сек", "Idle, sec"),
                            Value = condition.Seconds ?? 120,
                            Minimum = 0,
                            Maximum = 86_400,
                            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                            Width = 150,
                        };
                        idle.ValueChanged += (_, e) =>
                        {
                            if (double.IsNaN(e.NewValue)) return;
                            condition.Seconds = (int)Math.Round(e.NewValue);
                            changed();
                        };
                        parameters.Children.Add(idle);
                        break;
                }
            }

            kind.SelectionChanged += (_, _) =>
            {
                if (kind.SelectedItem is ComboBoxItem { Tag: string value })
                {
                    condition.Kind = value;
                    Fill();
                    changed();
                }
            };
            Fill();

            row.Children.Add(kind);
            row.Children.Add(parameters);
            row.Children.Add(negate);
            row.Children.Add(forSeconds);
            row.Children.Add(removeButton);
            root.Children.Add(row);
            return root;
        }

        ComboBox ColorBox(StatusDraft draft, Action changed)
        {
            var box = new ComboBox
            {
                Header = Loc.T("Цвет", "Color"),
                Width = 190,
                PlaceholderText = Loc.T("Выбрать", "Pick"),
            };

            for (var i = 0; i < PresenceUi.Palette.Length; i++)
            {
                var dot = new Ellipse
                {
                    Width = 10,
                    Height = 10,
                    Fill = PresenceUi.Brush(PresenceUi.Palette[i]),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var name = new TextBlock
                {
                    Text = PresenceUi.PaletteNames[i],
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                content.Children.Add(dot);
                content.Children.Add(name);
                box.Items.Add(new ComboBoxItem { Content = content, Tag = PresenceUi.Palette[i] });
            }

            var index = Array.IndexOf(PresenceUi.Palette, draft.Color);
            if (index >= 0) box.SelectedIndex = index;
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is ComboBoxItem { Tag: string color })
                {
                    draft.Color = color;
                    changed();
                }
            };
            return box;
        }

        void AddDraft()
        {
            var draft = new StatusDraft
            {
                Id = $"status-{Guid.NewGuid():N}"[..15],
                Label = Loc.T("Новый статус", "New status"),
                Color = PresenceUi.Palette[4],
                Conditions = [new ConditionDraft()],
            };
            drafts.Add(draft);
            list.Items.Add(BuildItem(draft));
            ScheduleSave();
        }

        add.Click += (_, _) => AddDraft();

        list.DragItemsCompleted += (_, _) =>
        {
            var ordered = list.Items.Cast<ListViewItem>()
                .Select(row => row.Tag)
                .OfType<StatusDraft>()
                .ToList();
            if (ordered.Count != drafts.Count) return;
            drafts.Clear();
            drafts.AddRange(ordered);
            ScheduleSave();
        };

        saveTimer = host.Dispatcher.CreateTimer();
        saveTimer.Interval = TimeSpan.FromMilliseconds(500);
        saveTimer.IsRepeating = false;
        saveTimer.Tick += (_, _) => _ = SaveAsync();

        list.Loaded += async (_, _) =>
        {
            if (loaded) return;
            loaded = true;
            drafts.Clear();
            list.Items.Clear();
            try
            {
                var definitions = (await host.Bus.CallAsync(host.PluginId, "statuses.get"))
                    .AsJson<List<StatusDefinition>>() ?? [];
                drafts.AddRange(definitions.Select(StatusDraft.From));
                foreach (var draft in drafts) list.Items.Add(BuildItem(draft));
            }
            catch (HubCallException ex)
            {
                ShowError(ex.Message);
            }
        };

        list.Unloaded += (_, _) =>
        {
            if (loaded) _ = SaveAsync();
            loaded = false;
            saveTimer?.Stop();
        };

        return list;
    }

    private static string Describe(StatusDraft draft)
    {
        if (draft.Manual) return Loc.T("ручной", "manual");
        if (draft.Conditions.Count == 0) return Loc.T("без условий", "no conditions");

        var parts = draft.Conditions.Select(DescribeCondition);
        return string.Join(draft.Match == "any" ? Loc.T(" или ", " or ") : Loc.T(" и ", " and "), parts);
    }

    private static string DescribeCondition(ConditionDraft condition)
    {
        var text = condition.Kind switch
        {
            "volume" => condition.Negate
                ? Loc.T($"Громкость < {condition.Number ?? 0:0}%", $"Volume < {condition.Number ?? 0:0}%")
                : Loc.T($"Громкость > {condition.Number ?? 0:0}%", $"Volume > {condition.Number ?? 0:0}%"),
            "sound" => condition.Negate ? Loc.T("тишина", "silent") : Loc.T("звук играет", "sound is playing"),
            "process" => Loc.T($"окно: {string.Join(", ", condition.Processes)}",
                $"window: {string.Join(", ", condition.Processes)}"),
            "idle" => condition.Negate
                ? Loc.T($"простой < {condition.Seconds ?? 0} с", $"idle < {condition.Seconds ?? 0} sec")
                : Loc.T($"простой ≥ {condition.Seconds ?? 0} с", $"idle ≥ {condition.Seconds ?? 0} sec"),
            "vr" => condition.Negate ? Loc.T("без VR", "no VR") : "VR",
            _ => condition.Kind,
        };

        return condition.ForSeconds is { } seconds and > 0
            ? Loc.T($"{text} ({seconds} с)", $"{text} ({seconds} sec)")
            : text;
    }

    private sealed class StatusDraft
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Color = PresenceUi.Palette[4];
        public bool Enabled = true;
        public bool Badge;
        public bool Manual;
        public int HoldSeconds;
        public string Match = "all";
        public List<ConditionDraft> Conditions = [];

        public Action RefreshHeader = () => { };
        public Ellipse? HeaderDot;
        public TextBlock? HeaderLabel;
        public TextBlock? HeaderSummary;

        public static StatusDraft From(StatusDefinition definition) => new()
        {
            Id = definition.Id,
            Label = definition.Label,
            Color = definition.Color,
            Enabled = definition.Enabled,
            Badge = definition.Badge,
            Manual = definition.Manual,
            HoldSeconds = definition.HoldSeconds,
            Match = definition.Match,
            Conditions = (definition.Conditions ?? []).Select(ConditionDraft.From).ToList(),
        };

        public StatusDefinition ToDefinition() => new(
            Id,
            Label.Trim(),
            Color,
            Enabled,
            Badge,
            Manual,
            HoldSeconds,
            Match,
            Conditions.Select(condition => condition.ToCondition()).ToList());
    }

    private sealed class ConditionDraft
    {
        public string Kind = "volume";
        public bool Negate;
        public double? Number = 30;
        public int? Seconds = 120;
        public int? ForSeconds;
        public List<string> Processes = [];

        public static ConditionDraft From(StatusCondition condition) => new()
        {
            Kind = condition.Kind,
            Negate = condition.Negate,
            Number = condition.Number,
            Seconds = condition.Seconds,
            ForSeconds = condition.ForSeconds,
            Processes = condition.Processes ?? [],
        };

        public StatusCondition ToCondition() => new(
            Kind,
            Negate,
            Number,
            Seconds,
            ForSeconds,
            Processes);
    }
}
