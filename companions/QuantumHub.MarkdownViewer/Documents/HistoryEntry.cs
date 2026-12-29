// #<UNRV>
namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Место, где побывала вкладка.</summary>
/// <param name="Path">Полный путь документа.</param>
/// <param name="Anchor">Имя заголовка или пустая строка.</param>
/// <param name="Scroll">Прокрутка. Если она есть, она важнее заголовка.</param>
internal sealed record HistoryEntry(string Path, string Anchor = "", double? Scroll = null);
