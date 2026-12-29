// #<UNRV>
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Рисует выноски, а остальные цитаты отдаёт обычному способу.</summary>
internal sealed class CalloutRenderer : HtmlObjectRenderer<QuoteBlock>
{
    private readonly QuoteBlockRenderer _plain = new();

    /// <inheritdoc/>
    protected override void Write(HtmlRenderer renderer, QuoteBlock quote)
    {
        if (Callout.Of(quote) is not { } callout)
        {
            _plain.Write(renderer, quote);
            return;
        }

        var (box, head) = callout.IsOpen is null ? ("div", "div") : ("details", "summary");
        renderer.EnsureLine();
        renderer.Write($"<{box} class=\"callout\" data-kind=\"{callout.Kind}\"{(callout.IsOpen == true ? " open" : string.Empty)}>");
        renderer.Write($"<{head} class=\"callout-title\">");
        if (callout.Title is { } title) renderer.WriteChildren(title);
        else renderer.WriteEscape(callout.DefaultTitle);
        renderer.WriteLine($"</{head}>");
        renderer.WriteChildren(quote);
        renderer.WriteLine($"</{box}>");
    }
}
