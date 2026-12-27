using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuantumHub.Client;
using QuantumHub.Contracts.Plugin;

namespace QuantumHub.Notifier;

/// <summary>Держит открытые окошки и складывает их столбиком в правом верхнем углу.</summary>
public sealed class NotificationOverlay
{
    private const double Spacing = 8;

    private readonly Dictionary<string, NotificationWindow> _keyed = new();
    private readonly List<NotificationWindow> _open = [];
    private double _marginRight;
    private double _marginTop;

    /// <summary>Нажата кнопка: ключ окошка и id кнопки.</summary>
    public event Action<string, string>? ActionClicked;

    /// <summary>Убирает окошко, если оно ещё открыто.</summary>
    /// <param name="key">Ключ окошка.</param>
    public void Hide(string key)
    {
        if (_keyed.TryGetValue(key, out var window)) window.Dismiss();
    }

    /// <summary>Показывает уведомление или обновляет окошко с тем же ключом.</summary>
    /// <param name="display">Что показать.</param>
    public void Show(NotificationDisplay display)
    {
        var key = display.Request.Key;
        if (string.IsNullOrEmpty(key) || !_keyed.TryGetValue(key, out var window))
        {
            window = new NotificationWindow();
            var created = window;
            window.ActionClicked += action => ActionClicked?.Invoke(key ?? string.Empty, action);
            window.Closed += (_, _) =>
            {
                _open.Remove(created);
                if (!string.IsNullOrEmpty(key)) _keyed.Remove(key);
                Arrange();
            };
            _open.Add(window);
            if (!string.IsNullOrEmpty(key)) _keyed[key] = window;
        }

        // Отступы берутся из последнего уведомления: окошко, закрывшееся позже, не должно вернуть старые.
        _marginRight = display.MarginRight;
        _marginTop = display.MarginTop;
        window.Update(display);
        Arrange();
    }

    // #<UNRV>
    /// <summary>Программа записи запустилась или закрылась.</summary>
    /// <param name="running">Работает ли она.</param>
    public void SetObs(bool running)
    {
        foreach (var window in _open) window.SetObs(running);
    }

    // #<UNRV>
    /// <summary>Ставит картинку в открытое окошко. Закрытое ради неё не возвращается.</summary>
    /// <param name="key">Ключ окошка.</param>
    /// <param name="image">Картинка в base64.</param>
    public void SetImage(string key, string image)
    {
        if (!_keyed.TryGetValue(key, out var window)) return;
        window.SetImage(image);
        Arrange();
    }

    private void Arrange()
    {
        var area = SystemParameters.WorkArea;
        var top = area.Top + _marginTop;
        foreach (var window in _open)
        {
            window.UpdateLayout();
            window.Left = area.Right - _marginRight - window.ActualWidth;
            window.Top = top;
            top += window.ActualHeight + Spacing;
        }
    }
}

/// <summary>Одно окошко: не забирает фокус и плавно исчезает само. Щелчки пропускает, если в нём нет кнопок.</summary>
public sealed class NotificationWindow : Window
{
    private const int ExStyle = -20;
    private const int Transparent = 0x20;
    private const int ToolWindow = 0x80;
    private const int NoActivate = 0x8000000;
    private const int Corner = 14;
    /// <summary>До скольких точек по стороне сжимается картинка, чтобы узнать её цвета.</summary>
    private const int SampleSize = 10;

    private static readonly Duration FadeIn = TimeSpan.FromMilliseconds(250);
    private static readonly Duration FadeOut = TimeSpan.FromMilliseconds(300);

    /// <summary>Картинка лежит в фоне: содержимое Border в WPF по скруглению не обрезается.</summary>
    private readonly Border _image = new() { CornerRadius = new CornerRadius(8) };
    private readonly Border _picture;
    private readonly Border _badge;

    private readonly TextBlock _title = new()
    {
        FontSize = 15,
        FontWeight = FontWeights.SemiBold,
        TextTrimming = TextTrimming.CharacterEllipsis,
        MaxWidth = 280,
    };

    private readonly TextBlock _subtitle = new()
    {
        FontSize = 12.5,
        Margin = new Thickness(0, 3, 0, 0),
        TextTrimming = TextTrimming.CharacterEllipsis,
        MaxWidth = 280,
    };

    private readonly StackPanel _actions = new()
    {
        Orientation = Orientation.Horizontal,
        Margin = new Thickness(0, 10, 0, 0),
        Visibility = Visibility.Collapsed,
    };

    private readonly DispatcherTimer _hide = new();
    private readonly Border _card;
    private NotificationPalette _palette = NotificationPalette.Dark;
    private NotificationDisplay? _display;
    private string? _capture;
    private bool _obsRunning;

    /// <summary>Нажата кнопка. Передаётся её id.</summary>
    public event Action<string>? ActionClicked;

    /// <summary>Создаёт окошко. Показано оно будет при первом обновлении.</summary>
    public NotificationWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Opacity = 0;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        _badge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
            CornerRadius = new CornerRadius(8),
            Visibility = Visibility.Collapsed,
            Child = new TextBlock
            {
                Text = "",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 22,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var imageHost = new Grid();
        imageHost.Children.Add(_image);
        imageHost.Children.Add(_badge);
        _picture = new Border { CornerRadius = new CornerRadius(8), Width = 56, Height = 56, Margin = new Thickness(0, 0, 12, 0), Child = imageHost };

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_title);
        text.Children.Add(_subtitle);
        text.Children.Add(_actions);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_picture);
        row.Children.Add(text);

        Content = _card = new Border
        {
            Margin = new Thickness(16),
            Padding = new Thickness(12),
            MinWidth = 240,
            CornerRadius = new CornerRadius(Corner),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 0, Opacity = 0.5 },
            Child = row,
        };

        _hide.Tick += (_, _) => Hide(true);
        SourceInitialized += (_, _) =>
        {
            ApplyStyle();
            ApplyCapture();
        };
    }

    // #<UNRV>
    /// <summary>Программа записи запустилась или закрылась.</summary>
    /// <param name="running">Работает ли она.</param>
    public void SetObs(bool running)
    {
        _obsRunning = running;
        ApplyCapture();
    }

    // #<UNRV>
    private void ApplyCapture() =>
        WindowCapture.Hide(new WindowInteropHelper(this).Handle, _capture == CaptureGuard.Always || _capture == CaptureGuard.WithObs && _obsRunning);

    /// <summary>Щелчки сквозь окошко мешают только кнопкам, поэтому только с ними окошко их ловит. Фокус не забирает всё равно.</summary>
    private void ApplyStyle()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;

        var style = GetWindowLong(handle, ExStyle) | ToolWindow | NoActivate;
        SetWindowLong(handle, ExStyle, _actions.Children.Count > 0 ? style & ~Transparent : style | Transparent);
    }

    private void ShowActions(IReadOnlyList<NotificationAction>? actions)
    {
        _actions.Children.Clear();
        foreach (var action in actions ?? []) _actions.Children.Add(ActionButton(action));
        _actions.Visibility = _actions.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyStyle();
    }

    /// <summary>Обычный Button забрал бы фокус и выглядел бы чужим, а здесь нужен только щелчок.</summary>
    private Border ActionButton(NotificationAction action)
    {
        // Полупрозрачный цвет текста подходит к любому фону.
        var text = _palette.Text;
        var normal = new SolidColorBrush(Color.FromArgb(36, text.R, text.G, text.B));
        var hover = new SolidColorBrush(Color.FromArgb(72, text.R, text.G, text.B));
        var button = new Border
        {
            Background = normal,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = Cursors.Hand,
            Child = new TextBlock { Text = action.Label, Foreground = new SolidColorBrush(text), FontSize = 12.5 },
        };
        button.MouseEnter += (_, _) => button.Background = hover;
        button.MouseLeave += (_, _) => button.Background = normal;
        button.MouseLeftButtonUp += (_, _) =>
        {
            ActionClicked?.Invoke(action.Id);
            Dismiss();
        };
        return button;
    }

    /// <summary>Обновляет содержимое и заново заводит таймер скрытия.</summary>
    /// <param name="display">Что показать.</param>
    public void Update(NotificationDisplay display)
    {
        var request = display.Request;
        _display = display;
        _capture = display.Capture;
        SetObs(display.ObsRunning);
        _title.Text = request.Title;
        _subtitle.Text = request.Subtitle ?? string.Empty;
        _subtitle.Visibility = string.IsNullOrEmpty(request.Subtitle) ? Visibility.Collapsed : Visibility.Visible;

        ShowImage(display, Decode(request.ImageBase64), false);
        _badge.Visibility = request.Badge == "pause" ? Visibility.Visible : Visibility.Collapsed;
        ShowActions(request.Actions);

        if (!IsVisible) Show();
        BeginAnimation(OpacityProperty,
            new DoubleAnimation(display.Opacity, FadeIn) { EasingFunction = new CubicEase() });

        _hide.Stop();
        _hide.Interval = TimeSpan.FromMilliseconds(display.DurationMs);
        _hide.Start();
    }

    // #<UNRV>
    /// <summary>Картинка пришла позже текста. Она появляется на своём месте, а окошко не показывается заново и дольше не висит.</summary>
    /// <param name="base64">Картинка в base64.</param>
    public void SetImage(string base64)
    {
        if (_display is not { } display || Decode(base64) is not { } image) return;
        ShowImage(display, image, true);
        ShowActions(display.Request.Actions);
    }

    // #<UNRV>
    /// <summary>Ставит картинку и цвета под неё. Если картинка ещё придёт, держит для неё место.</summary>
    private void ShowImage(NotificationDisplay display, BitmapSource? image, bool animate)
    {
        _image.Background = image is null ? null : new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        _image.BeginAnimation(OpacityProperty, animate ? new DoubleAnimation(0, 1, FadeIn) : null);
        _picture.Visibility = image is null && !display.Request.ImagePending ? Visibility.Collapsed : Visibility.Visible;
        Paint(display.ColorMode switch
        {
            "custom" => NotificationPalette.FromHex(display.Color),
            "picture" when image is not null => NotificationPalette.FromPixels(Sample(image)),
            _ => NotificationPalette.Dark,
        }, animate);
    }

    // #<UNRV>
    /// <summary>Красит окошко.</summary>
    private void Paint(NotificationPalette palette, bool animate)
    {
        _palette = palette;
        _card.Background = Brush(_card.Background, palette.Back, animate);
        _card.BorderBrush = Brush(_card.BorderBrush, palette.Border, animate);
        _title.Foreground = Brush(_title.Foreground, palette.Text, animate);
        _subtitle.Foreground = Brush(_subtitle.Foreground, palette.Secondary, animate);
        _picture.Background = new SolidColorBrush(Color.FromArgb(24, palette.Text.R, palette.Text.G, palette.Text.B));
    }

    // #<UNRV>
    /// <summary>Кисть нового цвета, при желании с плавным переходом от прежнего.</summary>
    private static SolidColorBrush Brush(Brush? before, Color color, bool animate)
    {
        var brush = new SolidColorBrush(color);
        if (animate && before is SolidColorBrush old) brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(old.Color, color, FadeIn));
        return brush;
    }

    // #<UNRV>
    /// <summary>Сжимает картинку до нескольких точек: отдельные детали не должны решать, какого она цвета.</summary>
    private static byte[] Sample(BitmapSource image)
    {
        var small = new TransformedBitmap(image, new ScaleTransform((double)SampleSize / image.PixelWidth, (double)SampleSize / image.PixelHeight));
        var plain = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var stride = plain.PixelWidth * 4;
        var pixels = new byte[stride * plain.PixelHeight];
        plain.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    /// <summary>Плавно закрывает окошко раньше срока.</summary>
    public void Dismiss() => Hide(true);

    private void Hide(bool animate)
    {
        _hide.Stop();
        if (!animate)
        {
            Close();
            return;
        }

        var fade = new DoubleAnimation(0, FadeOut);
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    private static BitmapImage? Decode(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(base64));
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 112;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or IOException)
        {
            return null; // Плохая картинка не повод терять уведомление.
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int value);
}
