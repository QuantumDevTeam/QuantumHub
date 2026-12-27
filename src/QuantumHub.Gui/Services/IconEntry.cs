// #<UNRV>
namespace QuantumHub.Gui.Services;

/// <summary>Иконка в списке хранилища. Копия записи из плагина Icons: общий у них только формат JSON.</summary>
/// <param name="Ref">Имя, например "icons:music/note".</param>
/// <param name="Title">Название для показа.</param>
/// <param name="Group">Откуда иконка.</param>
/// <param name="Mine">Добавил ли её пользователь.</param>
/// <param name="Glyph">Символ системного шрифта или null, если это картинка.</param>
public sealed record IconEntry(string Ref, string Title, string Group, bool Mine, string? Glyph = null);
