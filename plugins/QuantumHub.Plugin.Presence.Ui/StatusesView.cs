// #<UNRV>
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Shapes;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Ui;
using QuantumHub.Ui.Contracts;

namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Открытая вкладка «Статусы»: слева список с приоритетом, справа редактор выбранного статуса.</summary>
internal sealed class StatusesView
{
    private const double NarrowWidth = 640;

    private readonly IPluginUiHost _host;
    private readonly StatusesSession _session;
    private readonly StackPanel _root = new() { Spacing = 12 };
    private readonly InfoBar _error = new() { IsOpen = false, Severity = InfoBarSeverity.Error };
    private readonly Button _save = new() { Content = Loc.T("Сохранить", "Save") };
    private readonly Button _cancel = new() { Content = Loc.T("Отменить", "Cancel") };
    private readonly TextBlock _saveState = PresenceUi.Caption(string.Empty);
    private readonly Button _add = new() { Content = Loc.T("Добавить статус", "Add status"), IsEnabled = false };
    private readonly Button _retry = new() { Content = Loc.T("Повторить", "Retry") };
    private readonly Grid _body = new() { ColumnSpacing = 20, RowSpacing = 16 };
    private readonly ContentControl _editorHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ListView _list = new()
    {
        SelectionMode = ListViewSelectionMode.Single,
        CanReorderItems = true,
        CanDragItems = true,
        AllowDrop = true,
    };
    private readonly DispatcherQueueTimer _draftTimer;
    private readonly DispatcherQueueTimer _stateTimer;
    private StatusEditor? _editor;
    private StatusDraft? _selected;
    private bool _filling;
    private bool _asking;

    /// <summary>Создаёт вкладку.</summary>
    /// <param name="host">Связь с GUI и хабом.</param>
    public StatusesView(IPluginUiHost host)
    {
        _host = host;
        _session = new StatusesSession((method, payload) => host.Bus.CallAsync(host.PluginId, method, payload).AsTask());

        _root.Children.Add(PresenceUi.Caption(Loc.T("Чем выше статус, тем он важнее: показывается верхний из подходящих. Порядок меняется перетаскиванием.",
            "The higher the status, the more it matters: the topmost matching one is shown. Drag to reorder.")));
        _root.Children.Add(_error);
        _root.Children.Add(SaveBar());
        _root.Children.Add(_body);

        var left = new StackPanel { Spacing = 8 };
        left.Children.Add(_list);
        left.Children.Add(_add);
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _body.Children.Add(left);
        _body.Children.Add(_editorHost);
        _root.SizeChanged += (_, e) => Arrange(e.NewSize.Width < NarrowWidth);
        Arrange(narrow: false);
        ShowDirty();

        _draftTimer = Timer(TimeSpan.FromMilliseconds(500), repeat: false, () => _ = TryAsync(_session.FlushAsync));
        _stateTimer = Timer(TimeSpan.FromSeconds(1), repeat: true, () => _ = AskStatesAsync());

        _add.Click += (_, _) => Add();
        _retry.Click += (_, _) => _ = LoadAsync();
        _list.SelectionChanged += (_, _) => OnSelected();
        _list.DragItemsCompleted += (_, _) => OnReordered();
        _root.Loaded += (_, _) => _ = LoadAsync();
        _root.Unloaded += (_, _) =>
        {
            _draftTimer.Stop();
            _stateTimer.Stop();
            // Последняя правка могла не дождаться таймера.
            _ = TryAsync(_session.FlushAsync);
        };
    }

    /// <summary>Элемент для GUI.</summary>
    public FrameworkElement View => _root;

    private DispatcherQueueTimer Timer(TimeSpan interval, bool repeat, Action tick)
    {
        var timer = _host.Dispatcher.CreateTimer();
        timer.Interval = interval;
        timer.IsRepeating = repeat;
        timer.Tick += (_, _) => tick();
        return timer;
    }

    /// <summary>Сохранение и отмена. Видны всегда: появись они с первой правкой, поле уехало бы из-под курсора.</summary>
    private StackPanel SaveBar()
    {
        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var style)) _save.Style = style as Style;
        _save.Click += (_, _) => _ = SaveAsync();

        var confirm = new Button { Content = Loc.T("Выбросить правки", "Discard the changes") };
        var question = new StackPanel { Spacing = 12, MaxWidth = 280 };
        question.Children.Add(new TextBlock
        {
            Text = Loc.T("Вернуть статусы, которые работают сейчас? Правки пропадут.", "Go back to the statuses in use now? The changes will be lost."),
            TextWrapping = TextWrapping.Wrap,
        });
        question.Children.Add(confirm);
        var flyout = new Flyout { Content = question };
        confirm.Click += (_, _) =>
        {
            flyout.Hide();
            _ = CancelAsync();
        };

        _cancel.Flyout = flyout;

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        bar.Children.Add(_save);
        bar.Children.Add(_cancel);
        bar.Children.Add(_saveState);
        return bar;
    }

    /// <summary>На узком экране редактор встаёт под список.</summary>
    private void Arrange(bool narrow)
    {
        _body.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(280);
        _body.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        _body.ColumnSpacing = narrow ? 0 : 20;
        Grid.SetColumn(_editorHost, narrow ? 0 : 1);
        Grid.SetRow(_editorHost, narrow ? 1 : 0);
    }

    private async Task LoadAsync()
    {
        if (!await TryAsync(_session.LoadAsync))
        {
            _error.ActionButton = _retry;
            return;
        }

        Fill();
        _stateTimer.Start();
    }

    private async Task SaveAsync()
    {
        if (_session.Statuses.FirstOrDefault(status => !status.IsValid) is { } invalid)
        {
            Select(invalid);
            ShowError(Loc.T($"Статус «{invalid.Label}» заполнен не до конца, нужное поле отмечено красным.",
                $"The status \"{invalid.Label}\" is not complete, the field is marked in red."));
            return;
        }

        _draftTimer.Stop();
        _save.IsEnabled = false;
        var saved = await TryAsync(_session.SaveAsync);
        ShowDirty();
        // Пока шло сохранение, могли поменять что-то ещё.
        if (saved && _session.Dirty) _draftTimer.Start();
    }

    private async Task CancelAsync()
    {
        _draftTimer.Stop();
        if (await TryAsync(_session.CancelAsync)) Fill();
    }

    private void Add()
    {
        var status = new StatusDraft { Label = Loc.T("Новый статус", "New status"), Conditions = [new ConditionDraft()] };
        _session.Statuses.Add(status);
        _list.Items.Add(Item(status));
        Select(status);
        OnChanged();
    }

    private void Delete(StatusDraft status)
    {
        var index = _session.Statuses.IndexOf(status);
        _session.Statuses.Remove(status);
        Fill(Math.Min(index, _session.Statuses.Count - 1));
        OnChanged();
    }

    /// <summary>Строит список заново.</summary>
    private void Fill(int select = 0)
    {
        _filling = true;
        _list.Items.Clear();
        foreach (var status in _session.Statuses) _list.Items.Add(Item(status));
        _filling = false;

        _add.IsEnabled = true;
        _selected = null;
        _editor = null;
        _editorHost.Content = PresenceUi.Caption(Loc.T("Статусов пока нет.", "There are no statuses yet."));
        if (select >= 0 && select < _list.Items.Count) _list.SelectedIndex = select;
        ShowDirty();
    }

    private static ListViewItem Item(StatusDraft status)
    {
        var item = new ListViewItem { Tag = status, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8, 12, 8) };
        ShowItem(item, status);
        return item;
    }

    private static void ShowItem(ListViewItem item, StatusDraft status)
    {
        var dot = new Ellipse { Width = 10, Height = 10, Fill = PresenceUi.Brush(status.Color), VerticalAlignment = VerticalAlignment.Center };
        var label = new TextBlock
        {
            Text = status.LabelMissing ? Loc.T("Без названия", "No label") : status.Label,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var summary = PresenceUi.Caption(StatusText.Describe(status));
        summary.MaxLines = 2;
        summary.TextTrimming = TextTrimming.CharacterEllipsis;
        var texts = new StackPanel { Spacing = 2, Opacity = status.Enabled ? 1 : 0.6 };
        texts.Children.Add(label);
        texts.Children.Add(summary);

        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(texts, 1);
        row.Children.Add(dot);
        row.Children.Add(texts);
        item.Content = row;
        PresenceUi.Name(item, $"{label.Text}. {summary.Text}", tooltip: false);
    }

    private void Select(StatusDraft status) =>
        _list.SelectedItem = _list.Items.Cast<ListViewItem>().FirstOrDefault(item => ReferenceEquals(item.Tag, status));

    private void OnSelected()
    {
        // При перетаскивании список на мгновение остаётся без выбора, редактор от этого пропадать не должен.
        if (_filling || _list.SelectedItem is not ListViewItem { Tag: StatusDraft status } || ReferenceEquals(status, _selected)) return;
        _selected = status;
        _editor = new StatusEditor(status, OnChanged, () => Delete(status));
        _editorHost.Content = _editor.View;
        _ = AskStatesAsync();
    }

    private void OnReordered()
    {
        var order = _list.Items.Cast<ListViewItem>().Select(item => item.Tag).OfType<StatusDraft>().ToList();
        if (order.Count != _session.Statuses.Count || order.SequenceEqual(_session.Statuses)) return;
        _session.Statuses.Clear();
        _session.Statuses.AddRange(order);
        if (_selected is not null) Select(_selected);
        OnChanged();
    }

    private void OnChanged()
    {
        _session.Touch();
        if (_selected is not null && _list.Items.Cast<ListViewItem>().FirstOrDefault(item => ReferenceEquals(item.Tag, _selected)) is { } row)
            ShowItem(row, _selected);
        ShowDirty();
        _draftTimer.Stop();
        _draftTimer.Start();
    }

    private void ShowDirty()
    {
        _save.IsEnabled = _cancel.IsEnabled = _session.Dirty;
        _saveState.Text = !_session.Loaded ? string.Empty
            : _session.Dirty ? Loc.T("Черновик ещё не работает.", "The draft is not in use yet.")
            : Loc.T("Всё сохранено.", "Everything is saved.");
    }

    /// <summary>Спрашивает плагин, какие условия открытого статуса выполняются сейчас.</summary>
    private async Task AskStatesAsync()
    {
        if (_asking || _editor is not { } editor || editor.Conditions is not { Count: > 0 } conditions) return;
        _asking = true;
        try
        {
            var answer = await _host.Bus.CallAsync(_host.PluginId, "statuses.test", HubPayload.Json(conditions));
            if (ReferenceEquals(editor, _editor)) editor.ShowStates(answer.AsJson<List<bool>>() ?? []);
        }
        catch (Exception ex) when (ex is HubCallException or TimeoutException or OperationCanceledException)
        {
            // Это только подсказка: через секунду спросим снова.
        }
        finally
        {
            _asking = false;
        }
    }

    private async Task<bool> TryAsync(Func<Task> action)
    {
        try
        {
            await action();
            _error.IsOpen = false;
            _error.ActionButton = null;
            return true;
        }
        catch (Exception ex) when (ex is HubCallException or TimeoutException or OperationCanceledException)
        {
            ShowError(ex.Message);
            return false;
        }
    }

    private void ShowError(string message)
    {
        _error.ActionButton = null;
        _error.Message = message;
        _error.IsOpen = true;
    }
}
