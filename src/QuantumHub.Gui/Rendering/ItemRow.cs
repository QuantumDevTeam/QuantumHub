// #<UNRV>
using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Gui.Rendering;

/// <summary>Строка списка. Обновляется на месте: шкалы меняются несколько раз в секунду, и пересоздание сбивало бы наведение и ползунки.</summary>
internal sealed class ItemRow
{
    /// <summary>Пауза, после которой значение ползунка уходит в хаб.</summary>
    private static readonly TimeSpan SliderDebounce = TimeSpan.FromMilliseconds(120);

    private readonly FontIcon _icon = new() { FontSize = 18, Width = 24 };
    private readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
    private readonly TextBlock _detail = Fluent.Caption(string.Empty);
    private readonly LevelBar _level = new();
    private readonly TextBlock _badge = Fluent.Text(string.Empty, secondary: true);
    private readonly FontIcon _check = Fluent.Icon("\uE73E");
    private readonly Slider? _slider;
    private readonly TextBlock _sliderText = new() { MinWidth = 40, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherQueueTimer? _timer;
    private bool _applying;

    /// <summary>Создаёт строку.</summary>
    /// <param name="item">Что показать.</param>
    /// <param name="click">Нажали на строку.</param>
    /// <param name="change">Сдвинули ползунок.</param>
    public ItemRow(UiItem item, Action click, Action<double> change)
    {
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_title);
        text.Children.Add(_detail);
        if (item.Level is not null) text.Children.Add(_level);

        var cells = new List<(UIElement, GridLength)>();
        if (item.Icon is not null) cells.Add((_icon, Fluent.Auto));
        cells.Add((text, Fluent.Star));
        _badge.VerticalAlignment = VerticalAlignment.Center;
        cells.Add((_badge, Fluent.Auto));
        if (item.Value is not null)
        {
            _slider = new Slider { Minimum = 0, Maximum = 100, Width = 180, VerticalAlignment = VerticalAlignment.Center };
            // Перетаскивание порождает десятки изменений, хабу хватает последнего.
            _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _timer.Interval = SliderDebounce;
            _timer.IsRepeating = false;
            _timer.Tick += (_, _) => change(_slider.Value);
            _slider.ValueChanged += (_, _) =>
            {
                ShowValue();
                if (!_applying) _timer.Start();
            };
            cells.Add((_sliderText, Fluent.Auto));
            cells.Add((_slider, Fluent.Auto));
        }

        cells.Add((_check, Fluent.Auto));
        var grid = Fluent.Columns([.. cells]);
        if (item.Clickable)
        {
            var button = new Button
            {
                Content = grid,
                Padding = new Thickness(12, 10, 12, 10),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
            };
            button.Click += (_, _) => click();
            View = button;
        }
        else
        {
            View = new Border { Child = grid, Padding = new Thickness(12, 10, 12, 10) };
        }

        Update(item);
    }

    /// <summary>Элемент окна.</summary>
    public FrameworkElement View { get; }

    /// <summary>Из чего состоит строка. Пока это не поменялось, её можно обновлять на месте.</summary>
    /// <param name="item">Строка.</param>
    public static (string, bool, bool, bool, bool) Shape(UiItem item) =>
        (item.Id, item.Icon is not null, item.Level is not null, item.Value is not null, item.Clickable);

    /// <summary>Показывает новые значения.</summary>
    /// <param name="item">Строка с тем же составом.</param>
    public void Update(UiItem item)
    {
        _title.Text = item.Title;
        _title.FontWeight = item.Selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        AutomationProperties.SetName(View, item.Title);
        _detail.Text = item.Detail ?? string.Empty;
        _detail.Visibility = Visible(item.Detail is { Length: > 0 });
        _badge.Text = item.Badge ?? string.Empty;
        _badge.Visibility = Visible(item.Badge is { Length: > 0 });
        // Место под галочку есть всегда, где её может поставить щелчок: иначе шкалы были бы разной длины.
        _check.Visibility = Visible(item.Selected || item.Clickable);
        _check.Opacity = item.Selected ? 1 : 0;
        if (item.Icon is not null) _icon.Glyph = Fluent.Glyph(item.Icon);
        if (item.Level is { } level) _level.Set(level, item.Mark);

        // Пока ползунок ведут, старое значение из хаба не должно отбрасывать его назад.
        if (_slider is null || item.Value is not { } value || _timer!.IsRunning || _slider.FocusState == FocusState.Pointer && _slider.PointerCaptures is { Count: > 0 }) return;
        _applying = true;
        _slider.Value = value;
        _applying = false;
        ShowValue();
    }

    private void ShowValue() => _sliderText.Text = _slider!.Value.ToString("0", CultureInfo.CurrentCulture) + "%";

    private static Visibility Visible(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
}
