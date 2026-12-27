// #<UNRV>
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;

namespace QuantumHub.Mobile.App;

/// <summary>Общий вид пультов: цвета панели SteamVR, скругления, шрифты.</summary>
internal static class Look
{
    public static readonly Color Back = Color.Rgb(0x16, 0x17, 0x1C);
    public static readonly Color Tile = Color.Rgb(0x23, 0x26, 0x2E);
    public static readonly Color Control = Color.Rgb(0x33, 0x37, 0x42);
    public static readonly Color Accent = Color.Rgb(0x2B, 0x5B, 0xE6);
    public static readonly Color Danger = Color.Rgb(0xB0, 0x3A, 0x48);
    public static readonly Color Caption = Color.Rgb(0xA8, 0xAB, 0xB5);
    public static readonly Color Detail = Color.Argb(0xE0, 0xE6, 0xE8, 0xEE);

    /// <summary>Цвет плитки по её тону.</summary>
    public static Color OfTone(string tone) => tone switch { "accent" => Accent, "danger" => Danger, _ => Tile };

    /// <summary>Пиксели из единиц dp.</summary>
    public static int Dp(Context context, int value) => (int)(value * context.Resources!.DisplayMetrics!.Density);

    /// <summary>Скруглённый фон с откликом на нажатие.</summary>
    public static Drawable Background(Context context, Color color, int radius)
    {
        var shape = new GradientDrawable();
        shape.SetColor(color);
        shape.SetCornerRadius(Dp(context, radius));
        return new RippleDrawable(ColorStateList.ValueOf(Color.Argb(0x40, 255, 255, 255)), shape, null);
    }

    /// <summary>Строка текста.</summary>
    public static TextView Text(Context context, float size, Color color, bool strong = false)
    {
        var text = new TextView(context) { TextSize = size };
        text.SetTextColor(color);
        if (strong) text.Typeface = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal);
        return text;
    }

    /// <summary>Ставит текст и прячет пустую строку.</summary>
    public static void Show(this TextView view, string? text)
    {
        view.Text = text;
        view.Visibility = string.IsNullOrEmpty(text) ? ViewStates.Gone : ViewStates.Visible;
    }

    /// <summary>Рисунок кнопки по имени от плагина. Ноль — своего рисунка нет, нужна надпись.</summary>
    public static int Glyph(string? name) => name switch
    {
        "play" => Resource.Drawable.ic_play,
        "pause" => Resource.Drawable.ic_pause,
        "next" => Resource.Drawable.ic_next,
        "previous" => Resource.Drawable.ic_previous,
        "stop" => Resource.Drawable.ic_stop,
        "mic" => Resource.Drawable.ic_mic,
        _ => 0,
    };
}
