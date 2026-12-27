// #<UNRV>
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace QuantumHub.Gui.Rendering;

/// <summary>Выбор одного из нескольких кнопками в ряд: все варианты видны сразу.</summary>
internal sealed class Segments
{
    private readonly List<(string Value, ToggleButton Button)> _buttons = [];

    /// <summary>Создаёт ряд кнопок.</summary>
    /// <param name="options">Значения и подписи.</param>
    /// <param name="choose">Выбрали другое значение.</param>
    public Segments(IEnumerable<(string Value, string Label)> options, Action<string> choose)
    {
        foreach (var (value, label) in options)
        {
            var button = new ToggleButton { Content = label };
            // Click приходит только от пользователя, поэтому Set его не вызывает.
            button.Click += (_, _) =>
            {
                Set(value);
                choose(value);
            };
            _buttons.Add((value, button));
            View.Children.Add(button);
        }
    }

    /// <summary>Элемент окна.</summary>
    public StackPanel View { get; } = new() { Orientation = Orientation.Horizontal, Spacing = 4 };

    /// <summary>Отмечает значение.</summary>
    /// <param name="value">Значение.</param>
    public void Set(string value)
    {
        foreach (var (own, button) in _buttons) button.IsChecked = own == value;
    }
}
