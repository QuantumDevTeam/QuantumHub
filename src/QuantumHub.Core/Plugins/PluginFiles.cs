// #<UNRV>
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Core.Plugins;

/// <summary>
/// Проверяет, что в пакете есть всё, что назвал манифест: сборки и внешние программы. Без них плагин либо не запустится, либо
/// запустится и молча не покажет своих окон.
/// </summary>
internal static class PluginFiles
{
    /// <summary>Ищет первый недостающий файл.</summary>
    /// <param name="manifest">Манифест.</param>
    /// <param name="exists">Есть ли в пакете файл. Путь от папки плагина, через прямую черту.</param>
    /// <returns>Текст ошибки или <see langword="null"/>, если всё на месте.</returns>
    public static string? Problem(PluginManifest manifest, Func<string, bool> exists)
    {
        IEnumerable<string> files = [manifest.Service?.Assembly ?? string.Empty, manifest.Ui?.Assembly ?? string.Empty, .. manifest.Companions];
        var missing = files.Where(file => file.Length > 0).FirstOrDefault(file => !exists(file.Replace('\\', '/')));
        return missing is null ? null : Loc.T($"Пакет {manifest.Id} неполный: в нём нет {missing}.", $"The package {manifest.Id} is incomplete: {missing} is missing.");
    }
}
