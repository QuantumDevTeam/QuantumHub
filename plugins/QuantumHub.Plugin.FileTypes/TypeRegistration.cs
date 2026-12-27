// #<UNRV>
namespace QuantumHub.Plugin.FileTypes;

/// <summary>Как тип выглядит в реестре Windows.</summary>
/// <param name="ClassName">Имя класса: своё для типа файлов, а для схемы это сама схема.</param>
/// <param name="Extension">Расширение или null для схемы.</param>
/// <param name="Title">Название типа.</param>
/// <param name="Icon">Значение DefaultIcon.</param>
/// <param name="Commands">Чем открывать. Первая команда срабатывает по двойному щелчку, остальные видны в меню файла.</param>
internal sealed record TypeRegistration(string ClassName, string? Extension, string Title, string Icon, IReadOnlyList<TypeCommand> Commands);
