// #<UNRV>
using System.Globalization;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Syntax.Inlines;

namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>
/// Ссылки Obsidian: <c>[[Заметка]]</c>, <c>[[Заметка#Раздел|текст]]</c> и картинки <c>![[схема.png|300]]</c>. Другой файл
/// вместо картинки показывается ссылкой: вставлять заметку в заметку программа не умеет.
/// </summary>
internal sealed class WikiLinkParser : InlineParser
{
    /// <summary>Начало адреса такой ссылки: файл по ней ищут по всему хранилищу.</summary>
    public const string Scheme = "wiki:";

    /// <summary>Создаёт разбор.</summary>
    public WikiLinkParser() => OpeningCharacters = ['[', '!'];

    /// <inheritdoc/>
    public override bool Match(InlineProcessor processor, ref StringSlice slice)
    {
        var embed = slice.CurrentChar == '!';
        var start = slice.Start + (embed ? 1 : 0);
        if (string.CompareOrdinal(slice.Text, start, "[[", 0, 2) != 0 || start + 2 > slice.End) return false;
        var end = slice.Text.IndexOf("]]", start + 2, slice.End - start - 1, StringComparison.Ordinal);
        if (end < 0) return false;
        var inside = slice.Text[(start + 2)..end];
        if (inside.Length == 0 || inside.AsSpan().IndexOfAny('[', ']', '\n') >= 0) return false;

        // В таблице черту внутри ссылки пишут с обратной косой: [[Заметка\|текст]].
        var bar = inside.IndexOf('|');
        var target = (bar < 0 ? inside : inside[..bar]).TrimEnd('\\').Trim();
        var caption = bar < 0 ? string.Empty : inside[(bar + 1)..].Trim();
        if (target.Length == 0) return false;

        var link = new LinkInline(Scheme + Uri.EscapeDataString(target), string.Empty) { IsImage = embed && LinkPolicy.IsImage(target), IsClosed = true };
        if (link.IsImage) caption = "|" + caption;
        else if (caption.Length == 0) caption = target.TrimStart('#').Replace("#", " › ");
        link.AppendChild(new LiteralInline(caption));
        processor.Inline = link;
        slice.Start = end + 2;
        return true;
    }

    /// <summary>Отделяет от подписи картинки ширину: Obsidian пишет её после черты.</summary>
    /// <param name="caption">Подпись вида <c>текст|300</c> или <c>текст|300x200</c>.</param>
    public static (string Caption, string? Width) SplitWidth(string caption)
    {
        var bar = caption.LastIndexOf('|');
        if (bar < 0) return (caption, null);
        var size = caption[(bar + 1)..].Split('x')[0].Trim();
        return ushort.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var width) && width > 0
            ? (caption[..bar], size)
            : (caption.Trim('|'), null);
    }
}
