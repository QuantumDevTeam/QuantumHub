using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using QuantumHub.Contracts.Ui;
using Windows.UI;

namespace QuantumHub.Plugin.Presence.Ui;

/// <summary>Мелкие общие вещи обеих страниц.</summary>
internal static class PresenceUi
{
    // #<UNRV>
    private static (string Color, string Name)[] Palette =>
    [
        ("#E5484D", Loc.T("Красный", "Red")),
        ("#F5A524", Loc.T("Оранжевый", "Orange")),
        ("#F5D90A", Loc.T("Жёлтый", "Yellow")),
        ("#30A46C", Loc.T("Зелёный", "Green")),
        ("#3E9BFF", Loc.T("Голубой", "Blue")),
        ("#8E4EC6", Loc.T("Фиолетовый", "Purple")),
        ("#8B8D98", Loc.T("Серый", "Gray")),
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

    public static Border Card(FrameworkElement content, double padding = 16) => new()
    {
        Child = content,
        Background = Resource("CardBackgroundFillColorDefaultBrush"),
        BorderBrush = Resource("ControlStrokeColorDefaultBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(padding),
    };

    // #<UNRV>
    /// <summary>Мелкий второстепенный текст.</summary>
    public static TextBlock Caption(string text) => new()
    {
        Text = text,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = Resource("TextFillColorSecondaryBrush"),
    };

    /// <summary>Красная строка под полем.</summary>
    public static TextBlock Error(string text) => new()
    {
        Text = text,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Foreground = Resource("SystemFillColorCriticalBrush"),
    };

    /// <summary>Имя для экранного диктора и подсказка при наведении.</summary>
    public static void Name(FrameworkElement element, string name, bool tooltip = true)
    {
        AutomationProperties.SetName(element, name);
        if (tooltip) ToolTipService.SetToolTip(element, name);
    }

    // #<UNRV>
    /// <summary>Выпадающий список из готовых значений.</summary>
    public static ComboBox Choice<T>(T[] values, Func<T, string> text, T selected, double width, string name, Action<T> set)
    {
        var box = new ComboBox { Width = width, VerticalAlignment = VerticalAlignment.Center };
        Name(box, name);
        foreach (var value in values) box.Items.Add(text(value));
        box.SelectedIndex = Array.IndexOf(values, selected);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0) set(values[box.SelectedIndex]);
        };
        return box;
    }

    // #<UNRV>
    /// <summary>Поле целого числа с единицей измерения. Пустое поле возвращает прежнее число.</summary>
    public static FrameworkElement Number(double value, double maximum, string name, string unit, Action<double> set)
    {
        var box = new NumberBox
        {
            Value = value,
            Minimum = 0,
            Maximum = maximum,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Width = 90,
        };
        Name(box, name);
        box.ValueChanged += (_, e) =>
        {
            if (double.IsNaN(e.NewValue)) box.Value = double.IsNaN(e.OldValue) ? 0 : e.OldValue;
            else if (e.NewValue != Math.Round(e.NewValue)) box.Value = Math.Round(e.NewValue);
            else set(e.NewValue);
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(box);
        row.Children.Add(Caption(unit));
        return row;
    }

    // #<UNRV>
    /// <summary>Выбор цвета точки. Цвет не из палитры остаётся в списке, чтобы его не потерять.</summary>
    public static ComboBox ColorChoice(string selected, Action<string> set)
    {
        var colors = Palette.ToList();
        if (!colors.Any(color => color.Color.Equals(selected, StringComparison.OrdinalIgnoreCase))) colors.Add((selected, selected));

        var box = new ComboBox { Header = Loc.T("Цвет", "Color"), Width = 170 };
        foreach (var (color, name) in colors)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            content.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = Brush(color), VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(new TextBlock { Text = name });
            var item = new ComboBoxItem { Content = content };
            AutomationProperties.SetName(item, name);
            box.Items.Add(item);
        }

        box.SelectedIndex = colors.FindIndex(color => color.Color.Equals(selected, StringComparison.OrdinalIgnoreCase));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0) set(colors[box.SelectedIndex].Color);
        };
        return box;
    }
}
