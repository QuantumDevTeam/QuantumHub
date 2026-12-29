// #<UNRV>
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Оглавление документа.</summary>
internal static class Outline
{
    /// <summary>Собирает заголовки по порядку.</summary>
    /// <param name="document">Разобранный документ.</param>
    public static IReadOnlyList<OutlineItem> Of(MarkdownDocument document) =>
        document.Descendants<HeadingBlock>()
            .Select(heading => new OutlineItem(heading.Level, PlainText(heading.Inline).Trim(), heading.GetAttributes().Id ?? string.Empty))
            .Where(item => item.Title.Length > 0 && item.Id.Length > 0)
            .ToList();

    /// <summary>Находит заголовок, на который указывает ссылка: по имени, как на GitHub, или по тексту, как в Obsidian.</summary>
    /// <param name="outline">Оглавление.</param>
    /// <param name="anchor">То, что в ссылке после решётки.</param>
    /// <returns>Имя заголовка или <see langword="null"/>.</returns>
    public static string? Find(IReadOnlyList<OutlineItem> outline, string anchor)
    {
        // В Obsidian путь к заголовку бывает из нескольких частей: #Глава#Раздел.
        var last = anchor.Split('#', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
        return (outline.FirstOrDefault(item => item.Id.Equals(last, StringComparison.OrdinalIgnoreCase))
                ?? outline.FirstOrDefault(item => Simplify(item.Title) == Simplify(last)))?.Id;
    }

    /// <summary>Достаёт текст без разметки.</summary>
    /// <param name="inline">Содержимое абзаца или заголовка.</param>
    public static string PlainText(ContainerInline? inline) => inline is null ? string.Empty : string.Concat(inline.Select(one => one switch
    {
        LiteralInline literal => literal.Content.ToString(),
        CodeInline code => code.Content,
        LineBreakInline => " ",
        HtmlEntityInline entity => entity.Transcoded.ToString(),
        AutolinkInline link => link.Url,
        ContainerInline container => PlainText(container),
        _ => string.Empty,
    }));

    /// <summary>Знаки препинания Obsidian из ссылок на заголовки выбрасывает.</summary>
    private static string Simplify(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
}
