// #<UNRV>
using System.Text.RegularExpressions;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;

namespace QuantumHub.Core.Plugins;

/// <summary>Проверяет типы файлов, схемы ссылок и общие иконки манифеста. Всё это попадает в реестр Windows и имена файлов.</summary>
internal static partial class ManifestAssociations
{
    /// <summary>Расширения, которые запускают код или принадлежат самому хабу: перехватывать их плагину нельзя.</summary>
    private static readonly HashSet<string> ReservedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".qhp", ".exe", ".dll", ".com", ".scr", ".cpl", ".sys", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse",
        ".wsf", ".wsh", ".hta", ".msi", ".msp", ".msc", ".reg", ".inf", ".lnk", ".url", ".pif", ".application", ".appref-ms",
    };

    /// <summary>Схемы самой Windows, браузеров и хаба.</summary>
    private static readonly HashSet<string> ReservedSchemes = new(StringComparer.Ordinal)
    {
        "quantumhub", "http", "https", "file", "ftp", "mailto", "tel", "data", "javascript", "about", "blob", "shell", "search", "res",
    };

    [GeneratedRegex(@"^\.[A-Za-z0-9][A-Za-z0-9_-]{0,31}$")]
    private static partial Regex Extension();

    [GeneratedRegex(@"^[a-z][a-z0-9+-]{1,31}$")]
    private static partial Regex Scheme();

    /// <summary>Проверяет манифест.</summary>
    /// <param name="manifest">Манифест.</param>
    /// <exception cref="InvalidDataException">Манифест нарушает правила.</exception>
    public static void Check(PluginManifest manifest)
    {
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in manifest.Files)
        {
            if (!Extension().IsMatch(type.Extension)) throw Bad($"'{type.Extension}' не подходит как расширение. Нужна точка и одна часть, например \".song\".", $"'{type.Extension}' is not a valid extension. It needs a dot and one part, for example \".song\".");
            if (ReservedExtensions.Contains(type.Extension)) throw Bad($"Расширение '{type.Extension}' занято системой.", $"The extension '{type.Extension}' is reserved.");
            if (!extensions.Add(type.Extension)) throw Bad($"Расширение '{type.Extension}' объявлено дважды.", $"The extension '{type.Extension}' is declared twice.");
            if (type.Open == "app" && type.App.Length == 0) throw Bad($"У '{type.Extension}' указано open: \"app\", но нет самой программы в поле app.", $"'{type.Extension}' has open: \"app\" but no program in app.");
            if (type.Arguments.Length > 0 && !type.Arguments.Contains("%1")) throw Bad($"В аргументах для '{type.Extension}' нет %1, программа не узнает, какой файл открыть.", $"The arguments for '{type.Extension}' have no %1, so the program would not know which file to open.");
        }

        var schemes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var scheme in manifest.Schemes)
        {
            if (!Scheme().IsMatch(scheme.Name)) throw Bad($"'{scheme.Name}' не подходит как схема ссылок. Нужны строчные латинские буквы, цифры, плюс и дефис.", $"'{scheme.Name}' is not a valid link scheme. Use lowercase letters, digits, plus and hyphen.");
            if (ReservedSchemes.Contains(scheme.Name) || scheme.Name.StartsWith("ms-", StringComparison.Ordinal)) throw Bad($"Схема '{scheme.Name}' занята системой.", $"The scheme '{scheme.Name}' is reserved.");
            if (!schemes.Add(scheme.Name)) throw Bad($"Схема '{scheme.Name}' объявлена дважды.", $"The scheme '{scheme.Name}' is declared twice.");
        }

        foreach (var name in manifest.Icons.Keys)
        {
            if (!ManifestReader.ValidId().IsMatch(name)) throw Bad($"'{name}' не подходит как имя иконки.", $"'{name}' is not a valid icon name.");
        }
    }

    private static InvalidDataException Bad(string russian, string english) => new(Loc.T(russian, english));
}
