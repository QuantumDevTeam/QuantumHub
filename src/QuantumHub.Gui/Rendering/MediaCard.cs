// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Gui.Rendering;

/// <summary>Карточка трека, как в регуляторе громкости Windows: обложка, название, ход и кнопки.</summary>
internal sealed class MediaCard
{
    private const double CoverSize = 96;

    private readonly TextBlock _title = Fluent.Text(string.Empty, "SubtitleTextBlockStyle");
    private readonly TextBlock _subtitle = Fluent.Text(string.Empty, secondary: true);
    private readonly TextBlock _detail = Fluent.Caption(string.Empty);
    private readonly TextBlock _time = Fluent.Caption(string.Empty);
    private readonly LevelBar _progress = new();
    private readonly Border _cover = new() { Width = CoverSize, Height = CoverSize, CornerRadius = new CornerRadius(8), Background = Fluent.Resource("SubtleFillColorSecondaryBrush") };
    private readonly Button _toggle;
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
    private readonly Func<string, Task<ImageSource?>> _load;
    private double _position;
    private double _duration;
    private string _shownCover = string.Empty;

    /// <summary>Создаёт карточку.</summary>
    /// <param name="load">Загружает обложку по её ключу.</param>
    /// <param name="press">Нажали кнопку: "previous", "toggle" или "next".</param>
    public MediaCard(Func<string, Task<ImageSource?>> load, Action<string> press)
    {
        _load = load;
        foreach (var line in new[] { _title, _subtitle })
        {
            line.TextWrapping = TextWrapping.NoWrap;
            line.TextTrimming = TextTrimming.CharacterEllipsis;
        }

        _buttons.Children.Add(Key("\uE892", Loc.T("Предыдущий", "Previous"), () => press("previous")));
        _buttons.Children.Add(_toggle = Key("\uE768", Loc.T("Играть или пауза", "Play or pause"), () => press("toggle")));
        _buttons.Children.Add(Key("\uE893", Loc.T("Следующий", "Next"), () => press("next")));

        var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_title);
        text.Children.Add(_subtitle);
        text.Children.Add(_detail);
        text.Children.Add(Fluent.Columns((_progress, Fluent.Star), (_time, Fluent.Auto)));
        ShowNoCover();
        View = Fluent.Card(Fluent.Columns((_cover, Fluent.Auto), (text, Fluent.Star), (_buttons, Fluent.Auto)));
        SetState(string.Empty);
        ShowTime();
    }

    /// <summary>Сама карточка.</summary>
    public Border View { get; }

    /// <summary>Меняет название.</summary>
    /// <param name="text">Текст.</param>
    public void SetTitle(string text) => _title.Text = text;

    /// <summary>Меняет исполнителя.</summary>
    /// <param name="text">Текст.</param>
    public void SetSubtitle(string text) => _subtitle.Text = text;

    /// <summary>Меняет мелкую подпись.</summary>
    /// <param name="text">Текст.</param>
    public void SetDetail(string text) => _detail.Text = text;

    /// <summary>Меняет кнопки под состояние.</summary>
    /// <param name="state">"playing", "paused" или что-то ещё, если управлять нечем.</param>
    public void SetState(string state)
    {
        ((FontIcon)_toggle.Content).Glyph = state == "playing" ? "\uE769" : "\uE768";
        _buttons.Visibility = state is "playing" or "paused" ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Меняет место в треке.</summary>
    /// <param name="seconds">Секунды от начала.</param>
    public void SetPosition(double seconds)
    {
        _position = seconds;
        ShowTime();
    }

    /// <summary>Меняет длительность.</summary>
    /// <param name="seconds">Секунды, 0 — неизвестна.</param>
    public void SetDuration(double seconds)
    {
        _duration = seconds;
        ShowTime();
    }

    /// <summary>Меняет обложку.</summary>
    /// <param name="key">Ключ обложки: новый ключ значит новую картинку. Пустой — обложки нет.</param>
    public async void SetCover(string key)
    {
        if (key == _shownCover) return;
        _shownCover = key;
        var image = key.Length > 0 ? await _load(key) : null;
        // Пока эта загружалась, трек мог смениться.
        if (_shownCover != key) return;
        if (image is null) ShowNoCover();
        else (_cover.Child, _cover.Background) = (null, new ImageBrush { ImageSource = image, Stretch = Stretch.UniformToFill });
    }

    private void ShowNoCover()
    {
        _cover.Background = Fluent.Resource("SubtleFillColorSecondaryBrush");
        _cover.Child = new FontIcon { Glyph = "\uE8D6", FontSize = 36, Foreground = Fluent.Resource("TextFillColorTertiaryBrush") };
    }

    private void ShowTime()
    {
        var known = _duration > 0;
        _progress.Visibility = _time.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
        if (!known) return;
        _progress.Set(_position / _duration, null);
        _time.Text = $"{Time(_position)} / {Time(_duration)}";
    }

    private static string Time(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
    }

    private static Button Key(string glyph, string name, Action press)
    {
        var button = new Button { Content = Fluent.Icon(glyph), Width = 40, Height = 40, Padding = new Thickness(0) };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => press();
        return button;
    }
}
