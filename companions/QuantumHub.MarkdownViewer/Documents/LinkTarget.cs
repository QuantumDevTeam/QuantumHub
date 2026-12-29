// #<UNRV>
namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Куда ведёт ссылка.</summary>
/// <param name="Kind">Что с ней делать.</param>
/// <param name="Address">Полный путь или адрес.</param>
/// <param name="Anchor">Место в документе или пустая строка.</param>
internal sealed record LinkTarget(LinkKind Kind, string Address = "", string Anchor = "");
