// #<UNRV>
using System.Text.RegularExpressions;

namespace QuantumHub.Mobile.Protocol;

/// <summary>Ищет ссылку хаба в тексте, которым с приложением поделились: на ПК уходит только она, а не весь текст.</summary>
public static partial class HubLinkText
{
    // В адресе нет пробелов и кавычек, а скобки вокруг ссылки бывают в разметке.
    [GeneratedRegex(@"\bquantumhub:[^\s""'<>`()\[\]]+", RegexOptions.IgnoreCase)]
    private static partial Regex Link();

    /// <summary>Находит первую ссылку.</summary>
    /// <param name="text">Любой текст.</param>
    /// <returns>Ссылка или <see langword="null"/>.</returns>
    public static string? Find(string? text)
    {
        if (string.IsNullOrEmpty(text) || Link().Match(text) is not { Success: true } match) return null;

        // Знаки препинания в конце относятся к предложению, а не к ссылке.
        return match.Value.TrimEnd('.', ',', ';', ':', '!', '?', '*', '_');
    }
}
