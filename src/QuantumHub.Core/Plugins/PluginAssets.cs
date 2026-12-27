// #<UNRV>
using Google.Protobuf;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Core.Plugins;

/// <summary>
/// Читает ресурсы плагина: файл из его папки, ресурс сервисной сборки (<c>embedded:logo.png</c>) или любой другой сборки
/// из этой папки (<c>Acme.Assets.dll!logo.png</c>). Сборки при этом не загружаются, их код не выполняется.
/// </summary>
public static class PluginAssets
{
    /// <summary>Префикс ресурса сервисной сборки.</summary>
    private const string Embedded = "embedded:";
    /// <summary>Отделяет сборку от ресурса в ней.</summary>
    private const string InAssembly = ".dll!";

    /// <summary>Читает ресурс.</summary>
    /// <param name="directory">Папка плагина.</param>
    /// <param name="manifest">Манифест плагина.</param>
    /// <param name="name">Имя ресурса.</param>
    /// <exception cref="HubCallException">Ресурса нет или он за пределами папки плагина.</exception>
    public static AssetResponse Read(string directory, PluginManifest manifest, string name)
    {
        if (name.StartsWith(Embedded, StringComparison.Ordinal))
            return ReadResource(directory, manifest.Service?.Assembly ?? string.Empty, name[Embedded.Length..]);

        var mark = name.IndexOf(InAssembly, StringComparison.OrdinalIgnoreCase);
        if (mark > 0)
            return ReadResource(directory, name[..(mark + InAssembly.Length - 1)], name[(mark + InAssembly.Length)..]);

        var path = FindFile(directory, name);
        return new AssetResponse { Data = ByteString.CopyFrom(File.ReadAllBytes(path)), FileName = Path.GetFileName(path) };
    }

    private static AssetResponse ReadResource(string directory, string assembly, string resource)
    {
        var path = FindFile(directory, assembly);
        byte[]? bytes;
        try
        {
            // Без LogicalName компилятор называет ресурс через точки: icons/song.ico становится Acme.Assets.icons.song.ico.
            bytes = ManifestReader.ReadEmbedded(path, resource) ?? ManifestReader.ReadEmbedded(path, resource.Replace('/', '.'));
        }
        catch (BadImageFormatException)
        {
            bytes = null;
        }

        if (bytes is null)
            throw new HubCallException(StatusCode.NotFound, Loc.T($"В {assembly} нет ресурса '{resource}'.", $"{assembly} has no resource '{resource}'."));
        return new AssetResponse { Data = ByteString.CopyFrom(bytes), FileName = resource.Split('/')[^1] };
    }

    /// <summary>Полный путь к файлу плагина. Выйти за папку плагина через ".." нельзя.</summary>
    private static string FindFile(string directory, string name)
    {
        var root = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, name));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            throw new HubCallException(StatusCode.NotFound, Loc.T($"Нет файла '{name}'.", $"No asset '{name}'."));
        return path;
    }
}
