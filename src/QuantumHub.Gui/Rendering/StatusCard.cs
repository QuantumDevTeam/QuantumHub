// #<UNRV>
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using QuantumHub.Contracts.Ui;
using Windows.UI;

namespace QuantumHub.Gui.Rendering;

/// <summary>Состояние в одну строку: цветная точка, текст и кнопки справа.</summary>
internal sealed class StatusCard
{
    private readonly Ellipse _dot = new() { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) };
    private readonly Run _text = new() { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly Run _detail = new() { Foreground = Fluent.Resource("TextFillColorSecondaryBrush") };

    /// <summary>Создаёт строку.</summary>
    /// <param name="actions">Кнопки справа.</param>
    public StatusCard(IEnumerable<FrameworkElement> actions)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, IsTextSelectionEnabled = true };
        block.Inlines.Add(_text);
        block.Inlines.Add(_detail);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        foreach (var action in actions) buttons.Children.Add(action);
        View = Fluent.Card(Fluent.Columns((_dot, Fluent.Auto), (block, Fluent.Star), (buttons, Fluent.Auto)), 12);
        SetLevel(UiLevel.Off);
    }

    /// <summary>Сама карточка.</summary>
    public Border View { get; }

    /// <summary>Меняет главное.</summary>
    /// <param name="text">Текст.</param>
    public void SetText(string text) => _text.Text = text;

    /// <summary>Меняет подробность.</summary>
    /// <param name="text">Текст или пустая строка.</param>
    public void SetDetail(string text) => _detail.Text = text.Length > 0 ? "  ·  " + text : string.Empty;

    /// <summary>Меняет цвет точки.</summary>
    /// <param name="level">Одно из значений <see cref="UiLevel"/>.</param>
    public void SetLevel(string level) => _dot.Fill = new SolidColorBrush(level switch
    {
        UiLevel.Ok => Color.FromArgb(255, 34, 197, 94),
        UiLevel.Busy => Color.FromArgb(255, 59, 130, 246),
        UiLevel.Warning => Color.FromArgb(255, 234, 179, 8),
        UiLevel.Error => Color.FromArgb(255, 239, 68, 68),
        _ => Color.FromArgb(255, 148, 163, 184),
    });
}
