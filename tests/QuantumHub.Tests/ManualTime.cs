// #<UNRV>
namespace QuantumHub.Tests;

/// <summary>Часы, которые переводит тест.</summary>
internal sealed class ManualTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
    public override DateTimeOffset GetUtcNow() => Now;
}
