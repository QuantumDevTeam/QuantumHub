// #<UNRV>
namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Готовый к показу документ.</summary>
/// <param name="Html">Содержимое страницы.</param>
/// <param name="Outline">Оглавление.</param>
/// <param name="Images">Картинки, которые можно отдать странице: полные пути, номер в списке стоит в адресе.</param>
internal sealed record RenderedDocument(string Html, IReadOnlyList<OutlineItem> Outline, IReadOnlyList<string> Images);
