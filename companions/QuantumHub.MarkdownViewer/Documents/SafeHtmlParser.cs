// #<UNRV>
using System.Text.RegularExpressions;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Syntax.Inlines;

namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Единственное, что работает из HTML: перенос строки. Комментарии прячутся, остальное показывается текстом.</summary>
internal sealed partial class SafeHtmlParser : InlineParser
{
    /// <summary>Создаёт разбор.</summary>
    public SafeHtmlParser() => OpeningCharacters = ['<'];

    [GeneratedRegex(@"\G<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    /// <inheritdoc/>
    public override bool Match(InlineProcessor processor, ref StringSlice slice)
    {
        if (LineBreak().Match(slice.Text, slice.Start, slice.Length) is { Success: true } found)
        {
            processor.Inline = new LineBreakInline { IsHard = true };
            slice.Start += found.Length;
            return true;
        }

        if (!slice.MatchLowercase("<!--")) return false;
        var end = slice.Text.IndexOf("-->", slice.Start + 4, Math.Max(0, slice.End - slice.Start - 3), StringComparison.Ordinal);
        if (end < 0) return false;
        slice.Start = end + 3;
        return true;
    }
}
