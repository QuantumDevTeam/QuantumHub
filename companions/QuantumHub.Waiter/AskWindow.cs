// #<UNRV>
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Waiter;

/// <summary>Одно поле ввода по центру экрана. Enter отправляет текст, Esc закрывает.</summary>
public sealed class AskWindow : Window
{
    private readonly TextBox _box;
    private readonly Action _cancel;
    private bool _dismissed;

    /// <summary>Создаёт поле ввода.</summary>
    /// <param name="text">Текст, который уже показан.</param>
    /// <param name="submit">Что сделать с новым текстом.</param>
    /// <param name="cancel">Поле закрыли без ответа.</param>
    public AskWindow(string text, Action<string> submit, Action cancel)
    {
        _cancel = cancel;
        Title = Loc.T("Waiter: текст", "Waiter: text");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");

        _box = new TextBox
        {
            Text = text,
            MaxLength = 200,
            FontSize = 22,
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        var hint = new TextBlock
        {
            Text = Loc.T("Что показать?", "What to show?"),
            FontSize = 22,
            Foreground = new SolidColorBrush(Color.FromArgb(0x80, 255, 255, 255)),
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        var ok = new Border
        {
            Child = new TextBlock { Text = "⏎", FontSize = 20, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            Width = 44,
            Height = 40,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromRgb(0xE8, 0x5D, 0x8C)),
            Cursor = Cursors.Hand,
            Margin = new Thickness(12, 0, 0, 0),
        };

        void Submit()
        {
            if (_box.Text.Trim().Length > 0) submit(_box.Text);
        }

        void ShowHint() => hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowHint();
        _box.TextChanged += (_, _) => ShowHint();
        ok.MouseLeftButtonUp += (_, _) => Submit();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Submit();
            else if (e.Key == Key.Escape) Close();
            else return;
            e.Handled = true;
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(ok, 1);
        grid.Children.Add(hint);
        grid.Children.Add(_box);
        grid.Children.Add(ok);
        Content = new Border
        {
            Child = grid,
            Padding = new Thickness(18, 12, 12, 12),
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.FromArgb(0xF4, 0x1E, 0x1A, 0x30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)),
            BorderThickness = new Thickness(1),
        };

        Closing += (_, e) =>
        {
            if (_dismissed) return;
            // Закрывает поле плагин: он пришлёт снимок без просьбы.
            e.Cancel = true;
            _cancel();
        };
    }

    /// <summary>Показывает поле и забирает фокус, чтобы можно было сразу печатать.</summary>
    public void Summon()
    {
        Show();
        // Приложение запущено фоновым процессом, и Windows не даёт ему фокус. Привязка к потоку активного окна это обходит.
        var foreground = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var own = GetCurrentThreadId();
        var attached = foreground != 0 && foreground != own && AttachThreadInput(own, foreground, true);
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
        Activate();
        if (attached) AttachThreadInput(own, foreground, false);
        _box.Focus();
        _box.SelectAll();
    }

    /// <summary>Закрывает поле по решению плагина.</summary>
    public void Dismiss()
    {
        _dismissed = true;
        Close();
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attach, uint to, bool on);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
