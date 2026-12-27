// #<UNRV>
using QuantumHub.Contracts.Proto;

namespace QuantumHub.Plugin.FileTypes;

/// <summary>Тип файлов или схема ссылок, которую объявил плагин.</summary>
public sealed record TypeEntry
{
    /// <summary>Значение <see cref="DefaultOpen"/>: открывать программой.</summary>
    public const string App = "app";
    /// <summary>Значение <see cref="DefaultOpen"/>: отдавать плагину.</summary>
    public const string Hub = "hub";

    /// <summary>Id плагина.</summary>
    public required string PluginId { get; init; }
    /// <summary>Имя плагина для показа.</summary>
    public required string PluginName { get; init; }
    /// <summary>Расширение с точкой или имя схемы.</summary>
    public required string Name { get; init; }
    /// <summary>Схема ссылок, а не тип файлов.</summary>
    public bool IsScheme { get; init; }
    /// <summary>Название для показа.</summary>
    public required string Title { get; init; }
    /// <summary>Иконка из манифеста: своя у типа или общая у плагина.</summary>
    public string Icon { get; init; } = string.Empty;
    /// <summary>Есть ли у плагина код, которому можно отдать файл.</summary>
    public bool HasHub { get; init; }
    /// <summary>Полный путь к программе или пустая строка.</summary>
    public string AppPath { get; init; } = string.Empty;
    /// <summary>Название программы.</summary>
    public string AppTitle { get; init; } = string.Empty;
    /// <summary>Аргументы программы, "%1" значит путь к файлу.</summary>
    public string AppArguments { get; init; } = string.Empty;
    /// <summary>Чем открывать, пока пользователь не выбрал: <see cref="Hub"/> или <see cref="App"/>.</summary>
    public string DefaultOpen { get; init; } = Hub;

    /// <summary>Имя для настроек и узлов страницы.</summary>
    public string Key => $"{PluginId}/{Name}";

    /// <summary>Собирает всё, что объявили включённые плагины.</summary>
    /// <param name="plugins">Плагины от хаба.</param>
    public static IReadOnlyList<TypeEntry> From(IEnumerable<PluginInfo> plugins) =>
        [.. plugins.Where(plugin => plugin.Enabled).SelectMany(From)];

    private static IEnumerable<TypeEntry> From(PluginInfo plugin)
    {
        var manifest = plugin.Manifest;
        var name = manifest.Name.Length > 0 ? manifest.Name : manifest.Id;
        foreach (var type in manifest.Files)
        {
            var app = AppPathOf(plugin.Path, type.App);
            var hasHub = manifest.Service is not null;
            yield return new TypeEntry
            {
                PluginId = manifest.Id,
                PluginName = name,
                Name = type.Extension.ToLowerInvariant(),
                Title = type.Title.Length > 0 ? type.Title : name,
                Icon = type.Icon.Length > 0 ? type.Icon : manifest.Icon,
                HasHub = hasHub,
                AppPath = app,
                AppTitle = type.AppTitle.Length > 0 ? type.AppTitle : Path.GetFileNameWithoutExtension(app),
                AppArguments = type.Arguments.Length > 0 ? type.Arguments : "\"%1\"",
                DefaultOpen = app.Length > 0 && (type.Open == App || !hasHub) ? App : Hub,
            };
        }

        foreach (var scheme in manifest.Schemes)
        {
            yield return new TypeEntry
            {
                PluginId = manifest.Id,
                PluginName = name,
                Name = scheme.Name,
                IsScheme = true,
                Title = scheme.Title.Length > 0 ? scheme.Title : name,
                Icon = scheme.Icon.Length > 0 ? scheme.Icon : manifest.Icon,
                HasHub = manifest.Service is not null,
            };
        }
    }

    /// <summary>Программа задаётся от папки плагина или полным путём с переменными среды: сторонняя стоит где угодно.</summary>
    private static string AppPathOf(string folder, string app) =>
        app.Length == 0 ? string.Empty : Path.GetFullPath(Path.Combine(folder, Environment.ExpandEnvironmentVariables(app)));
}
