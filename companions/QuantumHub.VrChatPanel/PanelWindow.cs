using QuantumHub.Contracts.Ui;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;

namespace QuantumHub.VrChatPanel;

/// <summary>Мини-окно: предпросмотр чатбокса, личный статус и сообщения.</summary>
public sealed class PanelWindow : Window
{
    private const string Plugin = "cap:vrchat.chatbox";
    /// <summary>Сколько знаков помещается в чатбокс.</summary>
    private const int MaxText = 140;

    private readonly ChatBubble _preview = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBox _status = new() { MaxLength = MaxText };
    private readonly TextBox _chat = new() { MaxLength = MaxText };
    private readonly CheckBox _sending = new() { Content = Loc.T("Отправлять в VRChat", "Send to VRChat") };
    private readonly CheckBox _onTop = new() { Content = Loc.T("Поверх окон", "Always on top"), IsChecked = true };
    private readonly ListBox _statuses = new() { Height = 150, Margin = new Thickness(0, 6, 0, 0) };
    private HubClient? _client;
    private bool _applying;

    /// <summary>Собирает окно.</summary>
    public PanelWindow()
    {
        Title = "VRChat";
        Width = 340;
        SizeToContent = SizeToContent.Height;
        // Заголовка нет: окно таскают за любое свободное место, а закрывают крестиком в углу.
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        SmoothScroll.Enable(_statuses);
        ScrollViewer.SetHorizontalScrollBarVisibility(_statuses, ScrollBarVisibility.Disabled);
        MouseLeftButtonDown += (_, _) => DragMove();
        SourceInitialized += (_, _) => WindowCorners.Round(this);
        Topmost = true;
        ShowActivated = false;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 24;
        Top = area.Top + 140;

        var setStatus = Action(Loc.T("Поставить", "Set"));
        setStatus.Click += async (_, _) => await SetStatusAsync();
        _status.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter) await SetStatusAsync();
        };

        var send = Action(Loc.T("Отправить", "Send"));
        send.Click += async (_, _) => await SendAsync();
        _chat.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter) await SendAsync();
        };

        _statuses.MouseDoubleClick += async (_, _) =>
        {
            if (_statuses.SelectedItem is string status) await CallAsync("chatbox.status.set", status);
        };
        _statuses.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Delete && _statuses.SelectedItem is string status) await CallAsync("chatbox.status.remove", status);
        };

        OnSwitch(_sending, on => CallAsync("chatbox.sending.set", on ? "true" : "false"));

        OnSwitch(_onTop, on =>
        {
            Topmost = on;
            return CallAsync("chatbox.ontop.set", on ? "true" : "false");
        });

        _error.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        var hint = new TextBlock { Text = Loc.T("Два щелчка ставят, Delete убирает", "Double click sets, Delete removes"), FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var column = new StackPanel { Margin = new Thickness(12) };
        column.Children.Add(_preview.View);
        column.Children.Add(Label(Loc.T("Личный статус", "Personal status")));
        column.Children.Add(Row(_status, setStatus));
        column.Children.Add(_statuses);
        column.Children.Add(hint);
        column.Children.Add(Label(Loc.T("Сообщение в чат", "Chat message")));
        column.Children.Add(Row(_chat, send));
        var switches = Row(_sending, _onTop);
        switches.Margin = new Thickness(0, 8, 0, 0);
        column.Children.Add(switches);
        column.Children.Add(_error);

        var root = new Grid();
        root.Children.Add(column);
        root.Children.Add(CloseButton());
        Content = root;
    }

    // #<UNRV>
    /// <summary>
    /// Выполняет действие, когда переключатель сменил пользователь, а не хаб. Click для этого мало: экранный диктор меняет
    /// значение без щелчка.
    /// </summary>
    private void OnSwitch(CheckBox box, Func<bool, Task> changed)
    {
        box.Checked += async (_, _) =>
        {
            if (!_applying) await changed(true);
        };
        box.Unchecked += async (_, _) =>
        {
            if (!_applying) await changed(false);
        };
    }

    // #<UNRV>
    /// <summary>Крестик поверх предпросмотра.</summary>
    private Button CloseButton()
    {
        var button = new Button
        {
            Content = new TextBlock { Text = "\uE8BB", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10 },
            Foreground = Brushes.White,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 14, 14, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            ToolTip = Loc.T("Закрыть", "Close"),
        };
        AutomationProperties.SetName(button, Loc.T("Закрыть", "Close"));
        button.Click += (_, _) => Close();
        return button;
    }

    /// <summary>Подключает окно к хабу.</summary>
    /// <param name="client">Клиент.</param>
    public void Attach(HubClient client) => _client = client;

    /// <summary>Показывает новое состояние плагина.</summary>
    /// <param name="state">Состояние.</param>
    public void Apply(ChatboxState state)
    {
        _applying = true;
        _preview.Set(state.Preview);
        _sending.IsChecked = state.Sending;
        _onTop.IsChecked = Topmost = state.OnTop;
        WindowCapture.Hide(new WindowInteropHelper(this).Handle, state.HideFromCapture);
        if (!_status.IsKeyboardFocused) _status.Text = state.Status;

        // Состояние приходит при каждой смене текста, а новый список сбросил бы прокрутку.
        if (_statuses.ItemsSource is not IEnumerable<string> shown || !shown.SequenceEqual(state.Statuses))
        {
            var selected = _statuses.SelectedItem;
            _statuses.ItemsSource = state.Statuses;
            _statuses.SelectedItem = selected;
        }

        _applying = false;
    }

    private async Task SetStatusAsync()
    {
        if (!_applying) await CallAsync("chatbox.status.set", _status.Text);
    }

    private async Task SendAsync()
    {
        if (_chat.Text.Trim().Length == 0) return;
        if (await CallAsync("chatbox.chat.send", _chat.Text)) _chat.Clear();
    }

    private async Task<bool> CallAsync(string method, string text)
    {
        if (_client is null) return false;
        try
        {
            await _client.CallAsync(Plugin, method, HubPayload.Text(text));
            _error.Visibility = Visibility.Collapsed;
            return true;
        }
        catch (HubCallException ex)
        {
            _error.Text = ex.Message;
            _error.Visibility = Visibility.Visible;
            return false;
        }
    }

    private static Button Action(string text)
    {
        var button = new Button { Content = text, Margin = new Thickness(6, 0, 0, 0) };
        button.SetResourceReference(StyleProperty, "AccentButtonStyle");
        return button;
    }

    private static TextBlock Label(string text)
    {
        var label = new TextBlock { Text = text, Margin = new Thickness(0, 12, 0, 4) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return label;
    }

    private static Grid Row(UIElement input, UIElement action)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(action, 1);
        grid.Children.Add(input);
        grid.Children.Add(action);
        return grid;
    }
}
