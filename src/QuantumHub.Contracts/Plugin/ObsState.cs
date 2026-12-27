// #<UNRV>
namespace QuantumHub.Contracts.Plugin;

/// <summary>Ответ <see cref="CaptureGuard.StateMethod"/> и тело события <see cref="CaptureGuard.ChangedTopic"/>.</summary>
/// <param name="Running">Запущена ли программа записи.</param>
public sealed record ObsState(bool Running);
