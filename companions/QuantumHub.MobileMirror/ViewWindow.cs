using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;

namespace QuantumHub.MobileMirror;

/// <summary>
/// Окно одного показа: картинка во всё окно, сверху плашка с названием и кадрами в секунду, снизу панель кнопок. Обе
/// прячутся, если мышь не двигается. Крестик прячет окно в трей, показ при этом идёт дальше.
/// </summary>
internal sealed class ViewWindow : Window
{
    private const string Icons = "Segoe Fluent Icons, Segoe MDL2 Assets";

    private static readonly ResourceDictionary Styles = (ResourceDictionary)XamlReader.Parse("""
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Style x:Key="Round" TargetType="Button">
            <Setter Property="Width" Value="44"/>
            <Setter Property="Height" Value="44"/>
            <Setter Property="Margin" Value="4,0"/>
            <Setter Property="Foreground" Value="#F2F2F7"/>
            <Setter Property="Background" Value="Transparent"/>
            <Setter Property="FontSize" Value="17"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Focusable" Value="False"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="Button">
                  <Border x:Name="Face" CornerRadius="22" Background="{TemplateBinding Background}">
                    <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                      <Setter TargetName="Face" Property="Background" Value="#33FFFFFF"/>
                    </Trigger>
                    <Trigger Property="IsPressed" Value="True">
                      <Setter TargetName="Face" Property="Background" Value="#55FFFFFF"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>
          <Style x:Key="Pill" TargetType="Button">
            <Setter Property="Foreground" Value="White"/>
            <Setter Property="Background" Value="#5B5BF6"/>
            <Setter Property="FontSize" Value="15"/>
            <Setter Property="Padding" Value="26,10"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="Button">
                  <Border x:Name="Face" CornerRadius="20" Background="{TemplateBinding Background}" Padding="{TemplateBinding Padding}">
                    <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                      <Setter TargetName="Face" Property="Background" Value="#6E6EFF"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>
        </ResourceDictionary>
        """);

    private readonly HubClient _client;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _status = new() { Foreground = Brushes.White, FontSize = 13 };
    private readonly Border _pill;
    private readonly Border _toolbar;
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal };
    private readonly FrameworkElement _stopped;
    private readonly TextBlock _stoppedText;
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private readonly AudioPlayer _audio = new();
    private Button _liveButton = null!;
    private Button? _muteButton;
    private IDisposable? _frames;
    private IDisposable? _sound;
    private byte[]? _latest;
    private int _scheduled;
    private int _frameCount;
    private DateTime _fpsSince = DateTime.UtcNow;
    private string _size = string.Empty;
    private double _fps;
    private int _extraRotation;
    private bool _dismissing;
    private bool _fullscreen;
    private WindowState _restoreState;

    public ViewWindow(HubClient client, MobileView view)
    {
        _client = client;
        View = view;
        Resources.MergedDictionaries.Add(Styles);
        Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x12));
        MinWidth = 320;
        MinHeight = 320;

        _pill = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = _status,
            IsHitTestVisible = false,
        };

        _toolbar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x1E, 0x1E, 0x26)),
            CornerRadius = new CornerRadius(28),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 0, 0, 18),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = _buttons,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.5 },
        };

        _stoppedText = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xD0)),
            FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 16),
        };
        var reconnect = new Button { Content = Text.T("Подключить", "Connect"), Style = (Style)Styles["Pill"] };
        reconnect.Click += (_, _) => ToggleLive();
        _stopped = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _stoppedText, reconnect },
            Visibility = Visibility.Collapsed,
        };

        Content = new Grid { Children = { _image, _stopped, _pill, _toolbar } };

        _idle.Tick += (_, _) => Chrome(false);
        MouseMove += (_, _) => Chrome(true);
        MouseLeave += (_, _) => Chrome(false);
        MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left) ToggleFullscreen();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _fullscreen) ToggleFullscreen();
            if (e.Key == Key.F11) ToggleFullscreen();
            if (e.Key == Key.M) ToggleMute();
        };

        Closing += (_, e) =>
        {
            if (_dismissing) return;
            // Крестик прячет, а не останавливает: показ остаётся в трее.
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) =>
        {
            _frames?.Dispose();
            _sound?.Dispose();
            _audio.Dispose();
        };

        Size(view);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Attach(view);
    }

    public MobileView View { get; private set; }

    /// <summary>Идёт ли показ. Остановленное окно ждёт «Подключить».</summary>
    public bool IsLive { get; private set; }

    /// <summary>Окно закрыто совсем.</summary>
    public event Action? Dismissed;

    /// <summary>Подключает окно к показу: тот же или новый, например после переключения камеры.</summary>
    public void Attach(MobileView view)
    {
        var sizeChanged = view.Width != View.Width || view.Height != View.Height || view.Rotation != View.Rotation;
        View = view;
        IsLive = true;
        Title = view.Title;

        _frames?.Dispose();
        _sound?.Dispose();
        _frames = null;
        _sound = null;
        _ = SubscribeAsync(view);

        var transform = new TransformGroup();
        if (view.Mirror) transform.Children.Add(new ScaleTransform(-1, 1));
        var rotation = (((view.Rotation + _extraRotation) % 360) + 360) % 360;
        if (rotation != 0) transform.Children.Add(new RotateTransform(rotation));
        _image.LayoutTransform = transform;

        if (view.AudioTopic is not null) _audio.Start(view.AudioFormat);
        else _audio.Stop();

        BuildButtons();
        _stopped.Visibility = Visibility.Collapsed;
        if (sizeChanged && IsLoaded && !_fullscreen) Size(view);
        UpdateStatus();
        Chrome(true);
    }

    /// <summary>Показ закончился: окно остаётся с кнопкой «Подключить».</summary>
    public void Detach()
    {
        IsLive = false;
        _frames?.Dispose();
        _sound?.Dispose();
        _frames = null;
        _sound = null;
        _audio.Stop();
        _image.Source = null;
        _stoppedText.Text = Text.T("Показ остановлен", "Sharing stopped");
        _stopped.Visibility = Visibility.Visible;
        BuildButtons();
        UpdateStatus();
    }

    public void Reveal()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Отключить идущий показ или подключить остановленный. Решает плагин, окно только просит.</summary>
    public void ToggleLive()
    {
        var method = IsLive ? "view.close" : "view.open";
        if (!IsLive)
        {
            _stoppedText.Text = Text.T("Подключаюсь… Проверь телефон: он может спросить разрешение.",
                "Connecting… Check the phone: it may ask for permission.");
        }
        _ = CallOwnerAsync(method, new { key = View.Key });
    }

    /// <summary>Остановить показ и закрыть окно совсем.</summary>
    public void Dismiss()
    {
        if (IsLive) _ = CallOwnerAsync("view.close", new { key = View.Key });
        _dismissing = true;
        Close();
        Dismissed?.Invoke();
    }

    private async Task SubscribeAsync(MobileView view)
    {
        try
        {
            var frames = await _client.SubscribeAsync(view.Topic, e => OnFrame(e.Payload));
            IDisposable? sound = view.AudioTopic is { } audio ? await _client.SubscribeAsync(audio, e => _audio.Feed(e.Payload.Data.Span)) : null;
            await Dispatcher.InvokeAsync(() =>
            {
                // Пока подписывались, окно могли переключить на другой показ.
                if (View == view && IsLive)
                {
                    _frames = frames;
                    _sound = sound;
                }
                else
                {
                    frames.Dispose();
                    sound?.Dispose();
                }
            });
        }
        catch (Exception ex) when (ex is IOException or HubCallException or TimeoutException)
        {
            Program.Log(ex.ToString());
        }
    }

    private async Task CallOwnerAsync(string method, object body)
    {
        try
        {
            await _client.CallAsync(View.Owner, method, HubPayload.Json(body), TimeSpan.FromSeconds(120));
        }
        catch (Exception ex) when (ex is IOException or HubCallException or TimeoutException)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (!IsLive) _stoppedText.Text = ex.Message;
            });
        }
    }

    private void BuildButtons()
    {
        _buttons.Children.Clear();
        _liveButton = Round(IsLive ? "" : "", IsLive ? Text.T("Отключить", "Disconnect") : Text.T("Подключить", "Connect"), ToggleLive);
        _buttons.Children.Add(_liveButton);

        _muteButton = null;
        if (IsLive && View.AudioTopic is not null)
        {
            _muteButton = Round(_audio.Muted ? "" : "", Text.T("Звук телефона (M)", "Phone sound (M)"), ToggleMute);
            _buttons.Children.Add(_muteButton);
        }

        if (IsLive && View.Commands?.Contains("switch") == true)
            _buttons.Children.Add(Round("", Text.T("Другая камера", "Other camera"), () => _ = CallOwnerAsync("view.command", new { key = View.Key, command = "switch" })));

        _buttons.Children.Add(Round("", Text.T("Повернуть", "Rotate"), () =>
        {
            _extraRotation = (_extraRotation + 90) % 360;
            Attach(View with { });
        }));
        _buttons.Children.Add(Round(_fullscreen ? "" : "", Text.T("Во весь экран (F11)", "Full screen (F11)"), ToggleFullscreen));
        _buttons.Children.Add(Round("", Text.T("Спрятать в трей", "Hide to tray"), Hide));
        _buttons.Children.Add(Round("", Text.T("Остановить и закрыть", "Stop and close"), Dismiss));
    }

    private Button Round(string glyph, string tip, Action click)
    {
        var button = new Button
        {
            Style = (Style)Styles["Round"],
            Content = new TextBlock { Text = glyph, FontFamily = new FontFamily(Icons) },
            ToolTip = tip,
        };
        button.Click += (_, _) => click();
        return button;
    }

    private void ToggleMute()
    {
        if (View.AudioTopic is null) return;
        _audio.Muted = !_audio.Muted;
        if (_muteButton?.Content is TextBlock glyph) glyph.Text = _audio.Muted ? "" : "";
        UpdateStatus();
    }

    private void ToggleFullscreen()
    {
        _fullscreen = !_fullscreen;
        if (_fullscreen)
        {
            _restoreState = WindowState;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = _restoreState;
        }
        BuildButtons();
    }

    /// <summary>Показывает или прячет плашку и панель. Пока окно стоит, панель видна всегда: иначе не найти «Подключить».</summary>
    private void Chrome(bool visible)
    {
        if (!IsLive) visible = true;
        _idle.Stop();
        if (visible) _idle.Start();
        var target = visible ? 1.0 : 0.0;
        foreach (var element in new UIElement[] { _pill, _toolbar })
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(visible ? 120 : 400)));
        Cursor = visible ? null : Cursors.None;
    }

    private void Size(MobileView view)
    {
        var rotation = (((view.Rotation + _extraRotation) % 360) + 360) % 360;
        var (w, h) = rotation is 90 or 270 ? (view.Height, view.Width) : (view.Width, view.Height);
        var area = SystemParameters.WorkArea;
        var scale = Math.Min(Math.Min(area.Width * 0.85 / Math.Max(w, 1), area.Height * 0.85 / Math.Max(h, 1)), 1.5);
        Width = Math.Max(MinWidth, w * scale);
        Height = Math.Max(MinHeight, h * scale);
    }

    private void UpdateStatus()
    {
        var parts = new List<string> { View.Title };
        if (IsLive)
        {
            if (_size.Length > 0) parts.Add(_size);
            parts.Add($"{_fps:0} fps");
            if (View.AudioTopic is not null && _audio.Muted) parts.Add(Text.T("без звука", "muted"));
        }
        else
        {
            parts.Add(Text.T("остановлено", "stopped"));
        }
        _status.Text = string.Join("  ·  ", parts);
    }

    /// <summary>
    /// Кадр приходит не на потоке окна. Хранится только последний: если окно не успевает рисовать, промежуточные
    /// пропадают, и картинка не отстаёт от телефона.
    /// </summary>
    private void OnFrame(HubPayload payload)
    {
        if (payload.IsEmpty || !IsLive) return;
        Volatile.Write(ref _latest, payload.Data.ToArray());
        if (Interlocked.Exchange(ref _scheduled, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Render, Draw);
    }

    private void Draw()
    {
        Interlocked.Exchange(ref _scheduled, 0);
        var data = Interlocked.Exchange(ref _latest, null);
        if (data is null || !IsLive) return;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(data);
            bitmap.EndInit();
            bitmap.Freeze();
            _image.Source = bitmap;

            _frameCount++;
            var elapsed = DateTime.UtcNow - _fpsSince;
            if (elapsed.TotalSeconds >= 1)
            {
                _fps = _frameCount / elapsed.TotalSeconds;
                _size = $"{bitmap.PixelWidth}×{bitmap.PixelHeight}";
                _frameCount = 0;
                _fpsSince = DateTime.UtcNow;
                UpdateStatus();
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException)
        {
            // Битый кадр: следующий заменит.
        }
    }
}
