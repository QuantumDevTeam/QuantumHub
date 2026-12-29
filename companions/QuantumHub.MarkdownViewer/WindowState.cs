// #<UNRV>
using System.Text.Json;

namespace QuantumHub.MarkdownViewer;

/// <summary>То, что окно помнит между запусками. Размер хранится без учёта масштаба экрана, место в его пикселях.</summary>
internal sealed record WindowState
{
    /// <summary>Наименьшая ширина.</summary>
    public const double MinWidth = 480;
    /// <summary>Наименьшая высота.</summary>
    public const double MinHeight = 360;
    private const int VisibleMargin = 80;

    /// <summary>Левый край или <see langword="null"/>, если окно ещё не двигали.</summary>
    public int? X { get; init; }
    /// <summary>Верхний край.</summary>
    public int? Y { get; init; }
    /// <summary>Ширина.</summary>
    public double Width { get; init; } = 1180;
    /// <summary>Высота.</summary>
    public double Height { get; init; } = 820;
    /// <summary>Развёрнуто ли на весь экран.</summary>
    public bool IsMaximized { get; init; }
    /// <summary>Показано ли оглавление.</summary>
    public bool HasOutline { get; init; } = true;

    /// <summary>Читает файл. Если его нет или он испорчен, окно откроется как в первый раз.</summary>
    /// <param name="path">Файл.</param>
    public static WindowState Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<WindowState>(File.ReadAllText(path)) ?? new WindowState();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new WindowState();
        }
    }

    /// <summary>Пишет файл.</summary>
    /// <param name="path">Файл.</param>
    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Окно просто откроется на прежнем месте.
        }
    }

    /// <summary>Считает место окна: целиком не больше экрана и так, чтобы его было видно, даже если тот экран отключили.</summary>
    /// <param name="area">Рабочая область экрана: левый и верхний край, ширина и высота.</param>
    /// <param name="scale">Масштаб экрана, 1 – это 100%.</param>
    public (int X, int Y, int Width, int Height) Fit((int X, int Y, int Width, int Height) area, double scale)
    {
        var width = (int)Math.Min(Math.Max(Width, MinWidth) * scale, area.Width);
        var height = (int)Math.Min(Math.Max(Height, MinHeight) * scale, area.Height);
        var x = X ?? area.X + (area.Width - width) / 2;
        var y = Y ?? area.Y + (area.Height - height) / 2;
        return (Math.Clamp(x, area.X - width + VisibleMargin, area.X + area.Width - VisibleMargin),
                Math.Clamp(y, area.Y, area.Y + area.Height - VisibleMargin), width, height);
    }
}
