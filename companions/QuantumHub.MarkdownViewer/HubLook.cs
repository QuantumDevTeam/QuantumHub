// #<UNRV>
using System.Text.Json;

namespace QuantumHub.MarkdownViewer;

/// <summary>
/// Тема и фон, которые пользователь выбрал для окна хаба. Просмотрщик берёт их из файла настроек, поэтому сам хаб для этого
/// запускать не нужно.
/// </summary>
/// <param name="Theme"><c>light</c>, <c>dark</c> или <c>system</c>.</param>
/// <param name="Backdrop"><c>mica</c>, <c>micaAlt</c>, <c>acrylic</c> или <c>none</c>.</param>
internal sealed record HubLook(string Theme = "system", string Backdrop = "mica")
{
    /// <summary>Настройки окна обычного экземпляра хаба.</summary>
    public static string Default => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuantumHub", "gui.default.json");

    /// <summary>Читает настройки.</summary>
    /// <param name="path">Файл.</param>
    /// <returns>Выбранное оформление. Если файла нет, такое же, как у нового хаба.</returns>
    public static HubLook Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<HubLook>(File.ReadAllText(path)) ?? new HubLook();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new HubLook();
        }
    }
}
