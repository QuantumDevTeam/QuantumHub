// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace QuantumHub.Gui.Rendering;

/// <summary>Облачко с текстом над именем игрока, как его видят другие в VRChat.</summary>
internal sealed class ChatBubble
{
    /// <summary>Ширина облачка. В игре строка тоже переносится примерно на тридцати знаках.</summary>
    private const double BubbleWidth = 300;

    /// <summary>Высота вместе с фоном. Постоянная, чтобы страница под облачком не ездила, когда меняется число строк.</summary>
    private const double Height = 270;

    private readonly TextBlock _text = new()
    {
        Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
        FontSize = 16,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = true,
    };
    private readonly string _empty;

    /// <summary>Создаёт облачко.</summary>
    /// <param name="empty">Что показать вместо пустого текста.</param>
    /// <param name="name">Подпись под облачком.</param>
    public ChatBubble(string empty, string name)
    {
        _empty = empty;
        var dark = new SolidColorBrush(Color.FromArgb(230, 24, 27, 31));
        var bubble = new StackPanel();
        bubble.Children.Add(new Border { Background = dark, CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 12, 18, 12), MinWidth = 120, MaxWidth = BubbleWidth, Child = _text });
        bubble.Children.Add(new Polygon { Points = [new Point(0, 0), new Point(20, 0), new Point(10, 10)], Fill = dark, HorizontalAlignment = HorizontalAlignment.Center });
        var plate = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(200, 45, 50, 58)),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 4, 16, 5),
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock { Text = name, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
        };
        bubble.Children.Add(plate);

        // Фон похож на небо мира: на нём видно, что облачко полупрозрачное.
        View = new Border
        {
            CornerRadius = new CornerRadius(8),
            Height = Height,
            Padding = new Thickness(16, 20, 16, 20),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops = { new GradientStop { Color = Color.FromArgb(255, 74, 108, 150), Offset = 0 }, new GradientStop { Color = Color.FromArgb(255, 129, 146, 163), Offset = 1 } },
            },
            // Как в игре, облачко растёт вверх от имени. Совсем длинный текст уменьшается целиком.
            Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Bottom, Child = bubble },
        };
        Set(string.Empty);
    }

    /// <summary>Элемент окна.</summary>
    public Border View { get; }

    /// <summary>Меняет текст.</summary>
    /// <param name="text">Текст.</param>
    public void Set(string text)
    {
        _text.Text = text.Length > 0 ? text : _empty;
        _text.Opacity = text.Length > 0 ? 1 : 0.6;
    }
}
