// #<UNRV>
namespace QuantumHub.Plugin.Obs;

/// <summary>Уведомление в виджете.</summary>
/// <param name="Id">Id, свой у каждого показа.</param>
/// <param name="Key">Ключ окошка.</param>
/// <param name="Title">Заголовок.</param>
/// <param name="Subtitle">Вторая строка.</param>
/// <param name="Image">Картинка или <see langword="null"/>.</param>
/// <param name="Until">Когда убрать.</param>
public sealed record WidgetNotice(int Id, string? Key, string Title, string? Subtitle, byte[]? Image, DateTimeOffset Until);
