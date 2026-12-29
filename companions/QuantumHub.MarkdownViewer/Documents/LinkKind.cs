// #<UNRV>
namespace QuantumHub.MarkdownViewer.Documents;

/// <summary>Что делать со ссылкой.</summary>
internal enum LinkKind
{
    /// <summary>Перейти к месту в этом же документе.</summary>
    Anchor,
    /// <summary>Открыть другой документ Markdown.</summary>
    Document,
    /// <summary>Открыть в браузере или почтовой программе.</summary>
    External,
    /// <summary>Показать в проводнике. Сам файл не запускается.</summary>
    Reveal,
    /// <summary>Файла нет.</summary>
    Missing,
    /// <summary>Открывать нельзя.</summary>
    Blocked,
}
