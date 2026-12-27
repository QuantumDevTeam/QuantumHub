// #<UNRV>
namespace QuantumHub.Gui.Services;

/// <summary>Папка плагинов в меню и на странице «Плагины». Папок внутри папок нет.</summary>
public sealed record PluginFolder
{
    /// <summary>Название. Двух папок с одним названием не бывает.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Id плагинов. Удалённый плагин остаётся в списке: если его поставят снова, он вернётся в свою папку.</summary>
    public string[] Plugins { get; init; } = [];
    /// <summary>Иконка из хранилища. Пусто значит обычная папка.</summary>
    public string Icon { get; init; } = string.Empty;
    /// <summary>Раскрыта ли папка.</summary>
    public bool Open { get; init; } = true;
}
