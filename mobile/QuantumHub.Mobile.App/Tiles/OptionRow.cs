// #<UNRV>
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

namespace QuantumHub.Mobile.App;

/// <summary>Ряд кнопок одинаковой ширины: с рисунком, если телефон его знает, иначе с надписью.</summary>
internal sealed class OptionRow(ITileHost host, Action<string> pressed)
{
    private List<PanelOption> _shown = [];

    /// <summary>Сам ряд.</summary>
    public LinearLayout View { get; } = new(host.Context) { Orientation = Orientation.Horizontal };

    /// <summary>Показывает кнопки. Те же самые не пересоздаёт, чтобы не терять нажатие посередине.</summary>
    public void Update(List<PanelOption>? options, bool enabled)
    {
        options ??= [];
        if (!_shown.SequenceEqual(options))
        {
            _shown = options;
            View.RemoveAllViews();
            foreach (var option in options) View.AddView(Button(option), Place(View.ChildCount));
        }

        for (var i = 0; i < View.ChildCount; i++) View.GetChildAt(i)!.Enabled = enabled;
    }

    private LinearLayout.LayoutParams Place(int index) =>
        new(0, Look.Dp(host.Context, 48), 1) { LeftMargin = index == 0 ? 0 : Look.Dp(host.Context, 8) };

    private View Button(PanelOption option)
    {
        View button;
        if (Look.Glyph(option.Icon) is not 0 and var glyph)
        {
            var image = new ImageButton(host.Context);
            image.SetImageResource(glyph);
            button = image;
        }
        else
        {
            var text = new Button(host.Context) { Text = option.Title, TextSize = 15, StateListAnimator = null };
            text.SetAllCaps(false);
            text.SetTextColor(Color.White);
            button = text;
        }

        button.ContentDescription = option.Title;
        button.Background = Look.Background(host.Context, option.Active ? Look.Accent : Look.Control, 12);
        button.Click += (_, _) => pressed(option.Id);
        return button;
    }
}
