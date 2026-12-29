// #<UNRV>
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Выноска: цитата, которая начинается с <c>[!note]</c>. Так их пишут и GitHub, и Obsidian.</summary>
/// <param name="kind">Вид строчными буквами.</param>
/// <param name="isOpen">Развёрнута ли; <see langword="null"/>, если свернуть её нельзя.</param>
internal sealed class Callout(string kind, bool? isOpen)
{
    /// <summary>Вид строчными буквами.</summary>
    public string Kind => kind;
    /// <summary>Развёрнута ли; <see langword="null"/>, если свернуть её нельзя.</summary>
    public bool? IsOpen => isOpen;
    /// <summary>Заголовок, который написал автор документа.</summary>
    public ContainerInline? Title { get; private set; }

    /// <summary>Заголовок для вида, если своего нет.</summary>
    public string DefaultTitle => kind switch
    {
        "note" => Text.T("Заметка", "Note"),
        "info" => Text.T("Сведения", "Info"),
        "tip" or "hint" => Text.T("Совет", "Tip"),
        "important" => Text.T("Важно", "Important"),
        "warning" or "attention" => Text.T("Внимание", "Warning"),
        "caution" or "danger" => Text.T("Осторожно", "Caution"),
        "success" or "check" or "done" => Text.T("Готово", "Done"),
        "question" or "help" or "faq" => Text.T("Вопрос", "Question"),
        "example" => Text.T("Пример", "Example"),
        "quote" or "cite" => Text.T("Цитата", "Quote"),
        "bug" => Text.T("Ошибка", "Bug"),
        "todo" => Text.T("Сделать", "To do"),
        _ => char.ToUpperInvariant(kind[0]) + kind[1..],
    };

    /// <summary>Выноска этой цитаты, если она есть.</summary>
    /// <param name="quote">Цитата.</param>
    public static Callout? Of(QuoteBlock quote) => quote.GetData(typeof(Callout)) as Callout;

    /// <summary>Переносит первую строку выноски из текста в заголовок.</summary>
    /// <param name="quote">Цитата.</param>
    public static void TakeTitle(QuoteBlock quote)
    {
        if (Of(quote) is not { } callout || quote.FirstOrDefault() is not ParagraphBlock { Inline: { } text } paragraph) return;

        var title = new ContainerInline();
        while (text.FirstChild is { } next and not LineBreakInline)
        {
            next.Remove();
            title.AppendChild(next);
        }

        text.FirstChild?.Remove();
        if (text.FirstChild is null) quote.Remove(paragraph);
        if (!string.IsNullOrWhiteSpace(Outline.PlainText(title))) callout.Title = title;
    }
}
