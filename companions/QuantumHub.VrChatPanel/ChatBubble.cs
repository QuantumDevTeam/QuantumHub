// #<UNRV>
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.VrChatPanel;

/// <summary>Облачко с текстом над именем, как его видят другие в VRChat. На странице плагина в хабе такое же.</summary>
internal sealed class ChatBubble
{
    /// <summary>Высота вместе с фоном. Постоянная, чтобы кнопки под облачком не ездили, когда меняется число строк.</summary>
    private const double Height = 236;

    private readonly TextBlock _text = new() { Foreground = Brushes.White, FontSize = 14, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };

    /// <summary>Создаёт пустое облачко.</summary>
    public ChatBubble()
    {
        var dark = new SolidColorBrush(Color.FromArgb(230, 24, 27, 31));
        var bubble = new StackPanel();
        bubble.Children.Add(new Border { Background = dark, CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 10, 16, 10), MinWidth = 110, MaxWidth = 270, Child = _text });
        bubble.Children.Add(new Polygon { Points = [new Point(0, 0), new Point(20, 0), new Point(10, 10)], Fill = dark, HorizontalAlignment = HorizontalAlignment.Center });
        bubble.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(200, 45, 50, 58)),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 3, 16, 4),
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock { Text = Loc.T("Ты", "You"), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold },
        });
        View = new Border
        {
            CornerRadius = new CornerRadius(8),
            Height = Height,
            Padding = new Thickness(12, 16, 12, 14),
            Background = new LinearGradientBrush(Color.FromRgb(74, 108, 150), Color.FromRgb(129, 146, 163), 90),
            // Как в игре, облачко растёт вверх от имени. Совсем длинный текст уменьшается целиком.
            Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Bottom, Child = bubble },
        };
        Set(string.Empty);
    }

    /// <summary>Элемент окна.</summary>
    public Border View { get; }

    /// <summary>Меняет текст.</summary>
    /// <param name="text">Текст чатбокса.</param>
    public void Set(string text)
    {
        _text.Text = text.Length > 0 ? text : Loc.T("Пока пусто", "Nothing yet");
        _text.Opacity = text.Length > 0 ? 1 : 0.6;
    }
}
