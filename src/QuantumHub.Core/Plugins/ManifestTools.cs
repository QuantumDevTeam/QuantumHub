// #<UNRV>
using System.Text.RegularExpressions;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Core.Plugins;

/// <summary>Проверяет описания методов и событий для нейронок и скриптов, а заодно список внешних программ.</summary>
internal static partial class ManifestTools
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*$")]
    private static partial Regex Name();

    /// <summary>Проверяет манифест.</summary>
    /// <param name="manifest">Манифест.</param>
    /// <exception cref="InvalidDataException">Манифест нарушает правила.</exception>
    public static void Check(PluginManifest manifest)
    {
        var methods = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tool in manifest.Tools)
        {
            if (!Name().IsMatch(tool.Method)) throw Bad($"'{tool.Method}' не подходит как имя метода в tools.", $"'{tool.Method}' is not a valid method name in tools.");
            if (!methods.Add(tool.Method)) throw Bad($"Метод '{tool.Method}' описан в tools дважды.", $"The method '{tool.Method}' is described twice in tools.");
            if (tool.Description.Length == 0) throw Bad($"У метода '{tool.Method}' в tools нет описания.", $"The method '{tool.Method}' in tools has no description.");
            if (tool.Text.Length > 0 && tool.Parameters.Count > 0) throw Bad($"У метода '{tool.Method}' в tools должно быть что-то одно: text или parameters.", $"The method '{tool.Method}' in tools needs either text or parameters.");
            if (tool.Parameters.Any(parameter => parameter.Name.Length == 0) || tool.Parameters.DistinctBy(parameter => parameter.Name).Count() != tool.Parameters.Count)
                throw Bad($"У параметров метода '{tool.Method}' в tools должны быть разные имена.", $"The parameters of '{tool.Method}' in tools need different names.");
        }

        foreach (var item in manifest.Events)
        {
            if (!Name().IsMatch(item.Topic) || item.Description.Length == 0) throw Bad($"Событию '{item.Topic}' нужны топик и описание.", $"The event '{item.Topic}' needs a topic and a description.");
        }

        // Путь наружу позволил бы плагину выдать чужую программу за свою.
        foreach (var file in manifest.Companions)
        {
            if (file.Length == 0 || Path.IsPathRooted(file) || file.Split('/', '\\').Contains("..")) throw Bad($"'{file}' в companions должен быть путём внутри папки плагина.", $"'{file}' in companions must be a path inside the plugin folder.");
        }
    }

    private static InvalidDataException Bad(string russian, string english) => new(Loc.T(russian, english));
}
