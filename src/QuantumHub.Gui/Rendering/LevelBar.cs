// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace QuantumHub.Gui.Rendering;

/// <summary>Шкала уровня с чертой порога.</summary>
internal sealed partial class LevelBar : Grid
{
    private const double Track = 4;

    private readonly Border _fill = new() { CornerRadius = new CornerRadius(Track / 2), Height = Track, HorizontalAlignment = HorizontalAlignment.Left, Background = Fluent.Resource("AccentFillColorDefaultBrush") };
    private readonly Border _mark = new() { Width = 2, Height = 12, HorizontalAlignment = HorizontalAlignment.Left, Background = Fluent.Resource("TextFillColorPrimaryBrush"), Visibility = Visibility.Collapsed };
    private double _level;
    private double? _threshold;

    /// <summary>Создаёт пустую шкалу.</summary>
    public LevelBar()
    {
        Height = 12;
        Children.Add(new Border { CornerRadius = new CornerRadius(Track / 2), Height = Track, Background = Fluent.Resource("ControlStrongFillColorDisabledBrush") });
        Children.Add(_fill);
        Children.Add(_mark);
        SizeChanged += (_, _) => Place();
    }

    /// <summary>Показывает уровень.</summary>
    /// <param name="level">От 0 до 1.</param>
    /// <param name="mark">Черта от 0 до 1 или null.</param>
    public void Set(double level, double? mark)
    {
        _level = Math.Clamp(level, 0, 1);
        _threshold = mark;
        Place();
    }

    private void Place()
    {
        _fill.Width = ActualWidth * _level;
        _mark.Visibility = _threshold is null ? Visibility.Collapsed : Visibility.Visible;
        _mark.Margin = new Thickness(Math.Max(0, ActualWidth - _mark.Width) * Math.Clamp(_threshold ?? 0, 0, 1), 0, 0, 0);
    }
}
