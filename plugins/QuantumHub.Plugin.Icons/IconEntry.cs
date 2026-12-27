// #<UNRV>
namespace QuantumHub.Plugin.Icons;

/// <summary>Строка ответа <c>icons.list</c>.</summary>
/// <param name="Ref">Имя для манифестов и настроек.</param>
/// <param name="Title">Название для показа.</param>
/// <param name="Group">Откуда иконка, для показа.</param>
/// <param name="Mine">Добавил ли её пользователь: только такие можно удалить.</param>
/// <param name="Glyph">Символ шрифта Segoe Fluent Icons, если иконка из общего набора. По нему окно рисует её само, в цвете своей темы.</param>
public sealed record IconEntry(string Ref, string Title, string Group, bool Mine, string? Glyph = null);
