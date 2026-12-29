// #<UNRV>
namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Строка оглавления.</summary>
/// <param name="Level">Уровень заголовка, от 1 до 6.</param>
/// <param name="Title">Текст без разметки.</param>
/// <param name="Id">Имя заголовка на странице.</param>
internal sealed record OutlineItem(int Level, string Title, string Id);
