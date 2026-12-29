// #<UNRV>
using System.Text.RegularExpressions;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Syntax;

namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Узнаёт выноску по началу цитаты: <c>[!note]</c>, а со знаком <c>-</c> или <c>+</c> она сворачивается.</summary>
internal sealed partial class CalloutParser : InlineParser
{
    /// <summary>Создаёт разбор.</summary>
    public CalloutParser() => OpeningCharacters = ['['];

    [GeneratedRegex(@"\G\[!([A-Za-z][A-Za-z-]{0,30})\]([+-]?)")]
    private static partial Regex Mark();

    /// <inheritdoc/>
    public override bool Match(InlineProcessor processor, ref StringSlice slice)
    {
        if (processor.Block is not ParagraphBlock { Parent: QuoteBlock quote } paragraph || quote[0] != paragraph) return false;
        if (processor.Root?.FirstChild is not null || Callout.Of(quote) is not null) return false;
        if (Mark().Match(slice.Text, slice.Start, slice.Length) is not { Success: true } found) return false;

        quote.SetData(typeof(Callout), new Callout(found.Groups[1].Value.ToLowerInvariant(), found.Groups[2].Value switch
        {
            "+" => true,
            "-" => false,
            _ => null,
        }));
        slice.Start += found.Length;
        return true;
    }
}
