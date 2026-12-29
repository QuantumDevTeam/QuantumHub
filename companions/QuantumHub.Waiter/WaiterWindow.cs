// #<UNRV>
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Waiter;

/// <summary>
/// Окно с текстом и таймером. Обычное непрозрачное окно с заголовком и кнопкой на панели задач: иначе Discord не
/// предложит его для демонстрации. Содержимое растёт вместе с окном.
/// </summary>
public sealed class WaiterWindow : Window
{
    private const double BaseWidth = 800;
    private const double BaseHeight = 460;
    private const int CornerPreference = 33;
    private const int RoundCorners = 2;

    private readonly TextBlock _clock = Label(44, FontWeights.SemiBold);
    private readonly TextBlock _elapsed = Label(24, FontWeights.Normal);
    private readonly TextBlock _text = Label(64, FontWeights.Bold);
    private readonly StackPanel _history = new() { Margin = new Thickness(0, 0, 0, 10) };
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private long _since;
    private string? _picture;

    /// <summary>Создаёт скрытое окно.</summary>
    /// <param name="edit">Попросить новый текст.</param>
    /// <param name="close">Окно хотят закрыть.</param>
    public WaiterWindow(Action edit, Action close)
    {
        Title = "Waiter";
        Width = 640;
        Height = 368;
        MinWidth = 320;
        MinHeight = 184;
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowActivated = false;
        Background = Brushes.Black;
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            UseAeroCaptionButtons = false,
        });

        _text.TextWrapping = TextWrapping.Wrap;
        _clock.HorizontalAlignment = HorizontalAlignment.Right;
        _clock.VerticalAlignment = VerticalAlignment.Top;
        _clock.Margin = new Thickness(0, -8, 0, 0);
        _elapsed.HorizontalAlignment = HorizontalAlignment.Left;
        _elapsed.VerticalAlignment = VerticalAlignment.Top;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = Visibility.Hidden,
        };
        buttons.Children.Add(IconButton("\uE70F", Loc.T("Сменить текст", "Change the text"), edit));
        buttons.Children.Add(IconButton("\uE8BB", Loc.T("Закрыть", "Close"), close));
        MouseEnter += (_, _) => buttons.Visibility = Visibility.Visible;
        MouseLeave += (_, _) => buttons.Visibility = Visibility.Hidden;

        var bottom = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        bottom.Children.Add(_history);
        bottom.Children.Add(_text);

        var layout = new Grid { Margin = new Thickness(32, 26, 32, 26) };
        layout.Children.Add(bottom);
        layout.Children.Add(_elapsed);
        layout.Children.Add(_clock);
        layout.Children.Add(buttons);

        // Тень сверху и снизу, чтобы белый текст читался на любой картинке.
        Content = new Grid
        {
            LayoutTransform = _scale,
            Children = { layout },
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0x80, 12, 8, 28), 0),
                    new GradientStop(Color.FromArgb(0x10, 12, 8, 28), 0.35),
                    new GradientStop(Color.FromArgb(0xB8, 12, 8, 28), 1),
                },
            },
        };

        SizeChanged += (_, _) => _scale.ScaleX = _scale.ScaleY = Math.Min(ActualWidth / BaseWidth, ActualHeight / BaseHeight);
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) edit();
            else if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
        SourceInitialized += (_, _) =>
        {
            var round = RoundCorners;
            _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, CornerPreference, ref round, sizeof(int));
        };
        Closing += (_, e) =>
        {
            // Закрывает приложение плагин, когда узнает, что окно больше не нужно.
            e.Cancel = true;
            close();
        };
        _timer.Tick += (_, _) => Tick();
        IsVisibleChanged += (_, _) => _timer.IsEnabled = IsVisible;
    }

    /// <summary>Показывает новый снимок.</summary>
    /// <param name="snapshot">Снимок.</param>
    public void Update(WaiterSnapshot snapshot)
    {
        var options = snapshot.Window;
        _since = snapshot.SinceUnixMs;
        _text.Text = snapshot.Text;
        _text.FontSize = snapshot.Text.Length switch { <= 18 => 64, <= 50 => 46, <= 100 => 34, _ => 26 };
        _clock.Visibility = Shown(options.Clock);
        _elapsed.Visibility = Shown(options.Elapsed);
        _text.Visibility = Shown(options.Text);
        _history.Visibility = Shown(options.History && snapshot.History.Count > 0);
        Topmost = options.Topmost;

        _history.Children.Clear();
        foreach (var entry in Enumerable.Reverse(snapshot.History))
        {
            var line = Label(20, FontWeights.Normal);
            line.Opacity = 0.75;
            line.Text = $"{DateTimeOffset.FromUnixTimeMilliseconds(entry.UnixMs).LocalDateTime:HH:mm}  {entry.Text}";
            _history.Children.Add(line);
        }

        if (_picture != options.Picture)
        {
            _picture = options.Picture;
            Background = new ImageBrush(LoadPicture(options.Picture)) { Stretch = Stretch.UniformToFill };
        }

        Tick();
    }

    private void Tick()
    {
        _clock.Text = DateTime.Now.ToString("HH:mm");
        var passed = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(_since);
        if (passed < TimeSpan.Zero) passed = TimeSpan.Zero;
        _elapsed.Text = Loc.T("Прошло ", "Passed ") + $"{(int)passed.TotalHours:00}:{passed.Minutes:00}:{passed.Seconds:00}";
    }

    /// <summary>Картинка пользователя, а если её нет или она не читается — встроенная.</summary>
    private static BitmapSource LoadPicture(string path)
    {
        if (path.Length > 0)
        {
            try
            {
                return Load(new Uri(Path.GetFullPath(path)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                or FormatException or InvalidOperationException or COMException or OverflowException)
            {
                // Ниже встроенная.
            }
        }

        return Load(new Uri("pack://application:,,,/Assets/background.jpg"));
    }

    private static BitmapImage Load(Uri uri)
    {
        var image = new BitmapImage();
        image.BeginInit();
        // Файл читается сразу и целиком: иначе он остался бы занят, пока открыто окно.
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        image.DecodePixelWidth = 1920;
        image.UriSource = uri;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private static TextBlock Label(double size, FontWeight weight) => new()
    {
        FontSize = size,
        FontWeight = weight,
        Foreground = Brushes.White,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.6 },
    };

    private static Border IconButton(string glyph, string hint, Action click)
    {
        var button = new Border
        {
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 16,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            Width = 40,
            Height = 40,
            Margin = new Thickness(8, 0, 0, 0),
            CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(0x90, 20, 14, 40)),
            Cursor = Cursors.Hand,
            ToolTip = hint,
        };
        button.MouseLeftButtonDown += (_, e) => e.Handled = true;
        button.MouseLeftButtonUp += (_, _) => click();
        return button;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
