// #<UNRV>
namespace QuantumHub.Gui.Services;

/// <summary>Папка плагинов в меню и на странице «Плагины». Хранятся одним списком, вложенность задаёт <see cref="Parent"/>.</summary>
public sealed record PluginFolder
{
    /// <summary>Название. Двух папок с одним названием не бывает.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Id плагинов. Удалённый плагин остаётся в списке: если его поставят снова, он вернётся в свою папку.</summary>
    public string[] Plugins { get; init; } = [];
    // #<UNRV>
    /// <summary>В какой папке лежит эта. Пусто значит на верхнем уровне.</summary>
    public string Parent { get; init; } = string.Empty;
    /// <summary>Иконка из хранилища. Пусто значит обычная папка.</summary>
    public string Icon { get; init; } = string.Empty;
    /// <summary>Раскрыта ли папка.</summary>
    public bool Open { get; init; } = true;
}
