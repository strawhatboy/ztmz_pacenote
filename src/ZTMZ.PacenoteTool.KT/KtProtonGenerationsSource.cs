using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.KT;

internal sealed record KtProtonGenerationsFrame(WrcGenerationsSessionSnapshot? Snapshot,
    float? HandBrake, CarDamageSnapshot? Damage, HybridTelemetrySnapshot? Hybrid)
{
    public WrcGenerationsMemoryFrame? Telemetry { get; init; }
}

// The telemetry reader consumes the same metadata interface on both platforms. Never
// pair optional vehicle data with a different race timer or retain stale frames.
internal sealed class KtProtonGenerationsSource(Func<long>? clock = null) : IWrcGenerationsSessionSource
{
    private readonly Func<long> now = clock ?? (() => Environment.TickCount64);
    private readonly object gate = new();
    private KtProtonGenerationsFrame? frame;
    private long receivedAt;
    public void Update(KtProtonGenerationsFrame? value)
    {
        lock (gate) { frame = value; receivedAt = now(); }
    }
    private KtProtonGenerationsFrame? Current()
    {
        lock (gate) return now() - receivedAt is >= 0 and < 2000 ? frame : null;
    }
    public WrcGenerationsSessionSnapshot? Read() => Current()?.Snapshot;
    public float? ReadHandBrake() => Current()?.HandBrake;
    public CarDamageSnapshot? ReadDamage(ulong timer) => Current() is { } current &&
        current.Snapshot?.VehicleTimerAddress == timer ? current.Damage : null;
    public HybridTelemetrySnapshot? ReadHybrid(ulong timer) => Current() is { } current &&
        current.Snapshot?.VehicleTimerAddress == timer ? current.Hybrid : null;
    public void Dispose() => Update(null);
}
