// #<UNRV>
using QuantumHub.Contracts.Proto;

namespace QuantumHub.Gui.Services;

/// <summary>Раскладывает пункты трея так, как выбрал пользователь. От WinUI не зависит, поэтому проверяется тестами.</summary>
public static class TrayLayout
{
    /// <summary>Имя пункта в настройках окна.</summary>
    /// <param name="item">Пункт.</param>
    public static string Key(TrayMenuItem item) => $"{item.PluginId}/{item.ItemId}";

    /// <summary>Ставит пункты в порядке пользователя. Новые, которых он ещё не переставлял, идут в конце.</summary>
    /// <param name="items">Пункты от хаба.</param>
    /// <param name="settings">Настройки окна.</param>
    public static IReadOnlyList<TrayMenuItem> Order(IEnumerable<TrayMenuItem> items, GuiSettings settings) =>
        items.OrderBy(item => Array.IndexOf(settings.TrayOrder, Key(item)) is var index and >= 0 ? index : int.MaxValue).ToList();

    /// <summary>Подменю для показа: без скрытых и пустых пунктов. Место плагина задаёт его первый видимый пункт.</summary>
    /// <param name="items">Пункты от хаба.</param>
    /// <param name="settings">Настройки окна.</param>
    public static IReadOnlyList<TraySection> Sections(IEnumerable<TrayMenuItem> items, GuiSettings settings) =>
        Order(items, settings)
            .Where(item => item.Entries.Count > 0 && !settings.TrayHidden.Contains(Key(item)))
            .GroupBy(item => item.PluginId)
            .Select(group => new TraySection(group.First().PluginName, group.ToList()))
            .ToList();

    /// <summary>
    /// Порядок для сохранения. Пункты плагинов, которые сейчас не работают, в списке не видны, но свои места не теряют.
    /// </summary>
    /// <param name="saved">Сохранённый порядок.</param>
    /// <param name="shown">Порядок видимых пунктов после перестановки.</param>
    public static string[] Merge(IReadOnlyList<string> saved, IReadOnlyList<string> shown)
    {
        var next = new Queue<string>(shown);
        var result = saved.Select(key => shown.Contains(key) ? next.Dequeue() : key).ToList();
        result.AddRange(next);
        return [.. result];
    }
}
