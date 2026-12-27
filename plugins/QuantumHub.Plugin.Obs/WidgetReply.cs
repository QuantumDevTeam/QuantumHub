// #<UNRV>
namespace QuantumHub.Plugin.Obs;

/// <summary>Ответ виджету.</summary>
/// <param name="Body">Тело.</param>
/// <param name="ContentType">Его тип.</param>
public sealed record WidgetReply(byte[] Body, string ContentType);
