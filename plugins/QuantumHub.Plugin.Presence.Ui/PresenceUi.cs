using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Мелкие общие вещи обеих страниц.</summary>
internal static class PresenceUi
{
    public static readonly string[] Palette =
    [
        "#E5484D", "#F5A524", "#F5D90A", "#30A46C", "#3E9BFF", "#8E4EC6", "#8B8D98",
    ];

    public static readonly string[] PaletteNames =
    [
        "Красный", "Оранжевый", "Жёлтый", "Зелёный", "Голубой", "Фиолетовый", "Серый",
    ];

    public static Brush Resource(string key)
    {
        try
        {
            return Application.Current.Resources[key] as Brush
                   ?? new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        }
        catch (Exception ex) when (ex is KeyNotFoundException or ArgumentException)
        {
            return new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        }
    }

    public static Color ParseColor(string hex)
    {
        try
        {
            return Color.FromArgb(255,
                Convert.ToByte(hex[1..3], 16),
                Convert.ToByte(hex[3..5], 16),
                Convert.ToByte(hex[5..7], 16));
        }
        catch (Exception ex) when (ex is FormatException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return Color.FromArgb(255, 0x8B, 0x8D, 0x98);
        }
    }

    public static SolidColorBrush Brush(string hex) => new(ParseColor(hex));

    public static Border Pill(string label, string color)
    {
        var dot = new Ellipse { Width = 9, Height = 9, Fill = Brush(color), VerticalAlignment = VerticalAlignment.Center };
        var text = new TextBlock
        {
            Text = label,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 0, 0),
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        row.Children.Add(text);

        return new Border
        {
            Child = row,
            Background = Resource("CardBackgroundFillColorDefaultBrush"),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 5),
        };
    }

    public static Border Card(FrameworkElement content) => new()
    {
        Child = content,
        Background = Resource("CardBackgroundFillColorDefaultBrush"),
        BorderBrush = Resource("ControlStrokeColorDefaultBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(16),
    };

    public static string FormatSince(long sinceUnixMs)
    {
        var seconds = Math.Max(0, (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - sinceUnixMs) / 1000);
        if (seconds < 60) return "< 1 мин";
        var minutes = seconds / 60;
        if (minutes < 60) return $"{minutes} мин";
        return $"{minutes / 60} ч {minutes % 60:00} мин";
    }
}
