// #<UNRV>
namespace QuantumHub.MarkdownViewer.Misl;

/// <summary>Имя в коде, о котором сервер знает, что оно значит.</summary>
/// <param name="From">Начало от начала текста.</param>
/// <param name="To">Конец.</param>
/// <param name="Kind">Вид: <c>struct</c>, <c>function</c>, <c>property</c> и другие из протокола языковых серверов.</param>
internal sealed record MislName(int From, int To, string Kind);
