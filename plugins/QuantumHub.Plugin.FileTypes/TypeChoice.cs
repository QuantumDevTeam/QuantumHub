// #<UNRV>
namespace QuantumHub.Plugin.FileTypes;

/// <summary>Что пользователь выбрал для типа.</summary>
public sealed record TypeChoice
{
    /// <summary>Вписать ли тип в Windows. Сам плагин этого не решает.</summary>
    public bool On { get; init; }
    /// <summary>Чем открывать: <see cref="TypeEntry.Hub"/>, <see cref="TypeEntry.App"/> или null, если как задумал плагин.</summary>
    public string? Open { get; init; }
    /// <summary>Иконка из хранилища или null, если как задумал плагин.</summary>
    public string? Icon { get; init; }
}
