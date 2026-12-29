// #<UNRV>
namespace QuantumHub.MarkdownViewer;

/// <summary>Сообщение от страницы. Какие поля заполнены, зависит от вида.</summary>
internal sealed record PageMessage
{
    /// <summary>Вид: ready, link, key, scroll, heading, misl.</summary>
    public string Type { get; init; } = string.Empty;
    /// <summary>Адрес ссылки.</summary>
    public string Address { get; init; } = string.Empty;
    /// <summary>Открыть ли ссылку в новой вкладке.</summary>
    public bool NewTab { get; init; }
    /// <summary>Действие с клавиатуры или мыши.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Прокрутка.</summary>
    public double Top { get; init; }
    /// <summary>Имя заголовка на экране.</summary>
    public string Id { get; init; } = string.Empty;
    /// <summary>Номер вопроса о коде MiSL.</summary>
    public string Key { get; init; } = string.Empty;
    /// <summary>Язык кода.</summary>
    public string Language { get; init; } = string.Empty;
    /// <summary>Код.</summary>
    public string Code { get; init; } = string.Empty;
}
