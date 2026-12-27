// #<UNRV>
using System.Globalization;
using System.Windows.Media;

namespace QuantumHub.Notifier;

/// <summary>Цвета одного окошка.</summary>
/// <param name="Back">Фон.</param>
/// <param name="Border">Рамка.</param>
/// <param name="Text">Заголовок.</param>
/// <param name="Secondary">Вторая строка.</param>
public sealed record NotificationPalette(Color Back, Color Border, Color Text, Color Secondary)
{
    /// <summary>Какую долю яркости картинки берёт фон: на нём должен читаться белый текст.</summary>
    private const double BackShare = 0.2;
    /// <summary>Разница каналов, меньше которой картинка считается серой.</summary>
    private const int GrayLimit = 30;
    /// <summary>Яркость фона, после которой текст становится тёмным.</summary>
    private const double LightLimit = 0.55;

    /// <summary>Обычный вид: тот же, что у облачка VRChat Chatbox.</summary>
    public static NotificationPalette Dark { get; } = On(Color.FromRgb(24, 27, 31), Color.FromArgb(40, 255, 255, 255));

    /// <summary>Цвета вокруг выбранного фона. Текст сам становится тёмным или белым.</summary>
    /// <param name="hex">Цвет вида "#1E90FF".</param>
    /// <returns>Цвета или обычный вид, если это не цвет.</returns>
    public static NotificationPalette FromHex(string? hex)
    {
        var digits = (hex ?? string.Empty).Trim().TrimStart('#');
        if (digits.Length != 6 || !int.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return Dark;
        return On(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb), Color.FromArgb(50, 255, 255, 255));
    }

    /// <summary>
    /// Цвета под картинку: фон из её среднего цвета, сильно затемнённого, рамка из самого насыщенного.
    /// </summary>
    /// <param name="pixels">Точки уменьшенной картинки, по четыре байта: синий, зелёный, красный, прозрачность.</param>
    public static NotificationPalette FromPixels(ReadOnlySpan<byte> pixels)
    {
        var count = pixels.Length / 4;
        if (count == 0) return Dark;

        int red = 0, green = 0, blue = 0, best = -1;
        var accent = Colors.White;
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            byte b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            red += r;
            green += g;
            blue += b;
            var spread = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
            if (spread <= best) continue;
            best = spread;
            accent = Color.FromRgb(r, g, b);
        }

        red /= count;
        green /= count;
        blue /= count;
        // У серой картинки насыщенного цвета нет, поэтому рамка просто светлее её самой.
        if (best < GrayLimit) accent = Color.FromRgb(Lighter(red), Lighter(green), Lighter(blue));

        var back = Color.FromRgb((byte)(red * BackShare), (byte)(green * BackShare), (byte)(blue * BackShare));
        return On(back, Color.FromArgb(140, accent.R, accent.G, accent.B));

        static byte Lighter(int channel) => (byte)Math.Min(255, channel + 80);
    }

    private static NotificationPalette On(Color back, Color border)
    {
        var light = (0.299 * back.R + 0.587 * back.G + 0.114 * back.B) / 255 > LightLimit;
        var text = light ? Color.FromRgb(20, 22, 26) : Colors.White;
        return new NotificationPalette(back, border, text, Color.FromArgb(190, text.R, text.G, text.B));
    }
}
