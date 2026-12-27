// #<UNRV>
namespace QuantumHub.Plugin.FileTypes;

/// <summary>Команда открытия.</summary>
/// <param name="Title">Надпись в меню файла.</param>
/// <param name="Line">Командная строка, "%1" значит файл или ссылка.</param>
internal sealed record TypeCommand(string Title, string Line);
