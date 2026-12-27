// #<UNRV>
namespace QuantumHub.Plugin.MobilePresence;

/// <summary>Ответ presence.get. Своя копия: общий с плагином Presence только JSON.</summary>
/// <param name="Enabled">Показываются ли статусы.</param>
/// <param name="Primary">Главный статус.</param>
/// <param name="Badges">Остальные.</param>
public sealed record PresenceState(bool Enabled, PresenceState.Item? Primary, IReadOnlyList<PresenceState.Item>? Badges)
{
    /// <summary>Статус.</summary>
    /// <param name="Label">Текст.</param>
    public sealed record Item(string Label);

    /// <summary>Ручной статус из manual.get.</summary>
    /// <param name="Id">Id.</param>
    /// <param name="Label">Текст.</param>
    /// <param name="Active">Включён ли.</param>
    public sealed record Manual(string Id, string Label, bool Active);
}
