// #<UNRV>
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Parsers.Inlines;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>
/// Превращает текст Markdown в содержимое страницы. HTML из документа становится обычным текстом. Расширение Markdig
/// <c>GenericAttributes</c> включать нельзя: с ним документ мог бы дописать тегам свои атрибуты.
/// </summary>
internal static class MarkdownPage
{
    private static readonly MarkdownPipeline Pipeline = Build();

    /// <summary>Разбирает документ.</summary>
    /// <param name="path">Полный путь к файлу: от него считаются пути картинок.</param>
    /// <param name="text">Текст файла.</param>
    /// <param name="images">Начало адреса картинок, дальше идёт номер. У каждого показа своё, иначе браузер взял бы прежнюю картинку.</param>
    public static RenderedDocument Render(string path, string text, string images = "/image/")
    {
        var document = Markdown.Parse(text, Pipeline);
        var found = new List<string>();
        foreach (var link in document.Descendants<LinkInline>().Where(link => link.IsImage).ToList()) PlaceImage(link, path, images, found);
        foreach (var quote in document.Descendants<QuoteBlock>()) Callout.TakeTitle(quote);

        using var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        renderer.ObjectRenderers.Replace<QuoteBlockRenderer>(new CalloutRenderer());
        renderer.Render(document);
        return new RenderedDocument(writer.ToString(), Outline.Of(document), found);
    }

    private static MarkdownPipeline Build()
    {
        var builder = new MarkdownPipelineBuilder()
            .UseYamlFrontMatter()
            .UsePipeTables()
            .UseTaskLists()
            .UseEmphasisExtras()
            .UseAutoLinks()
            .UseFootnotes()
            .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
            .DisableHtml();
        builder.InlineParsers.InsertBefore<LinkInlineParser>(new CalloutParser());
        builder.InlineParsers.InsertBefore<LinkInlineParser>(new WikiLinkParser());
        builder.InlineParsers.InsertBefore<AutolinkInlineParser>(new SafeHtmlParser());
        return builder.Build();
    }

    /// <summary>Картинка с диска получает номер, а любая другая становится ссылкой: сама страница никуда не ходит.</summary>
    private static void PlaceImage(LinkInline image, string document, string prefix, List<string> images)
    {
        var (caption, width) = WikiLinkParser.SplitWidth(Outline.PlainText(image));
        if (LinkPolicy.ImagePath(document, image.Url ?? string.Empty) is { } path)
        {
            if (!images.Contains(path)) images.Add(path);
            image.Url = prefix + images.IndexOf(path);
            if (width is null) return;
            image.GetAttributes().AddProperty("width", width);
        }
        else
        {
            image.IsImage = false;
            image.GetAttributes().AddClass("image-off");
            if (caption.Length == 0) caption = Text.T("картинка", "image");
        }

        image.Clear();
        image.AppendChild(new LiteralInline(caption));
    }
}
