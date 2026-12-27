using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using QuantumHub.Client;

namespace QuantumHub.PresenceHud;

/// <summary>
/// Строка статусов над панелью задач. Окно не забирает фокус и пропускает щелчки. Положение
/// пересчитывается по прямоугольнику панели задач, поэтому при её появлении строка поднимается вместе с ней.
/// </summary>
public sealed class PresenceHudWindow : Window
{
    private const int ExStyle = -20;
    private const int Transparent = 0x20;
    private const int ToolWindow = 0x80;
    private const int NoActivate = 0x8000000;
    private const uint SwpNoSize = 0x1;
    private const uint SwpNoActivate = 0x10;
    private const uint SwpNoOwnerZOrder = 0x200;
    private const uint MonitorDefaultToPrimary = 1;
    private static readonly nint HwndTopmost = new(-1);

    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    private readonly DispatcherTimer _watch = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(33),
    };

    private PresenceSnapshot? _snapshot;
    private string? _contentKey;
    private bool _hasContent;
    private bool _hideRequested;

    /// <summary>Создаёт скрытое окно. Показано оно будет при первом непустом снимке.</summary>
    public PresenceHudWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Left = -10000;
        Top = -10000;
        Opacity = 0;
        Content = _row;

        SourceInitialized += (_, _) =>
        {
            ApplyStyle();
            ApplyCapture();
        };
        Loaded += (_, _) => _watch.Start();
        Closed += (_, _) => _watch.Stop();
        _watch.Tick += (_, _) => Tick();
    }

    /// <summary>Показывает новый снимок. Пустой снимок скрывает строку.</summary>
    public void Update(PresenceSnapshot snapshot)
    {
        _snapshot = snapshot;
        ApplyCapture();
        var items = Items(snapshot);
        if (!snapshot.Enabled || items.Count == 0)
        {
            _hasContent = false;
            FadeOut();
            return;
        }

        _hideRequested = false;
        var key = Key(snapshot, items);
        if (key != _contentKey)
        {
            _contentKey = key;
            Rebuild(items);
        }

        _hasContent = true;
        if (!IsVisible) Show();
        UpdateLayout();
        Reposition();
        FadeIn();
    }

    private static List<PresenceItem> Items(PresenceSnapshot snapshot)
    {
        var items = new List<PresenceItem>(snapshot.Badges);
        if (snapshot.Primary is { } primary) items.Add(primary);
        return items;
    }

    private static string Key(PresenceSnapshot snapshot, List<PresenceItem> items) =>
        $"{snapshot.Enabled}|{string.Join(';', items.Select(item => $"{item.Id}:{item.Label}:{item.Color}"))}";

    private void Rebuild(List<PresenceItem> items)
    {
        _row.Children.Clear();
        foreach (var item in items)
        {
            var pill = Pill(item);
            pill.Margin = new Thickness(_row.Children.Count == 0 ? 0 : 6, 0, 0, 0);
            _row.Children.Add(pill);
        }
    }

    private static Border Pill(PresenceItem item)
    {
        var dot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = Parse(item.Color),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var text = new TextBlock
        {
            Text = item.Label,
            FontSize = 12.5,
            Foreground = Brushes.White,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(dot);
        content.Children.Add(text);

        return new Border
        {
            Child = content,
            Background = new SolidColorBrush(Color.FromArgb(0xB4, 20, 20, 26)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 4, 9, 4),
        };
    }

    private static Brush Parse(string color)
    {
        try
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException)
        {
            return Brushes.Gray;
        }
    }

    private void Tick()
    {
        if (_snapshot is null) return;

        if (_snapshot.Hud.HideInFullscreen && IsFullscreen())
        {
            if (IsVisible) HideNow();
            return;
        }

        if (_hasContent && !IsVisible)
        {
            Show();
            UpdateLayout();
            Reposition();
            FadeIn();
        }

        Reposition();
    }

    private void FadeIn()
    {
        if (!IsVisible) Show();
        if (Opacity >= 0.9) return;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0.96, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new CubicEase(),
        });
    }

    private void FadeOut()
    {
        if (!IsVisible) return;
        _hideRequested = true;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase(),
        };
        fade.Completed += (_, _) =>
        {
            if (_hideRequested) Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private void HideNow()
    {
        _hideRequested = true;
        Hide();
    }

    // #<UNRV>
    /// <summary>Прячет строку от записи экрана, если плагин попросил.</summary>
    private void ApplyCapture() => WindowCapture.Hide(new WindowInteropHelper(this).Handle, _snapshot?.Hud.HideFromCapture == true);

    private void ApplyStyle()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;
        SetWindowLong(handle, ExStyle,
            GetWindowLong(handle, ExStyle) | Transparent | ToolWindow | NoActivate);
    }

    private void Reposition()
    {
        if (!IsVisible || ActualWidth <= 0 || ActualHeight <= 0) return;

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;

        var monitor = MonitorFromPoint(new POINT(), MonitorDefaultToPrimary);
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return;

        var bar = FindWindow("Shell_TrayWnd", null);
        var barRect = new RECT();
        var taskbar = bar != 0 && GetWindowRect(bar, out barRect) ? TaskbarRevealPx(info, barRect) : 0;

        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        var right = (int)((_snapshot?.Hud.MarginRight ?? 20) * dpi.DpiScaleX);
        var gap = (int)((_snapshot?.Hud.MarginBottom ?? 8) * dpi.DpiScaleY);

        SetWindowPos(handle, HwndTopmost,
            info.Monitor.Right - right - width,
            info.Monitor.Bottom - taskbar - gap - height,
            0, 0, SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);
    }

    /// <summary>Сколько панели задач реально видно: у скрытой остаётся полоска в 2 px.</summary>
    private static int TaskbarRevealPx(in MONITORINFO monitor, in RECT bar)
    {
        if (bar.Bottom <= bar.Top || bar.Bottom < monitor.Monitor.Bottom - 1) return 0;
        var shown = monitor.Monitor.Bottom - bar.Top;
        return shown <= 4 ? 0 : Math.Min(shown, bar.Bottom - bar.Top);
    }

    private static bool IsFullscreen() =>
        SHQueryUserNotificationState(out var state) == 0 && state is 3 or 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFO
    {
        public int Size;
        public RECT Monitor;
        public RECT Work;
        public uint Flags;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int value);

    [DllImport("user32.dll")]
    private static extern nint FindWindow(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(POINT point, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);
}
