using System;
using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters;

internal sealed record Dr2ProtonFrame(string Kind)
{
    public int Version { get; init; } = 1;
    public string GameId { get; init; } = "dr2";
    public string? Token { get; init; }
    public string? Error { get; init; }
    public bool Verified { get; init; }
    public float Idle { get; init; }
    public float Maximum { get; init; }
    public Dr2StartLightsSnapshot? Lights { get; init; }
    public Dr2RaceStateSnapshot? Race { get; init; }
    public Dr2VehicleTelemetry? Vehicle { get; init; }
}

internal static class Dr2ProtonProtocol
{
    public static readonly ProtonGameIdentity Game = new("dr2", "dirtrally2", DirtRally2.SteamAppId);
    public static string RelayPath => Path.Combine(Path.GetDirectoryName(typeof(DirtRally2).Assembly.Location)!,
        "DR2Proton", "ZTMZ.Dr2.ProtonRelay.exe");
    private const int MaximumPayload = 65536;
    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true, MaxDepth = 24 };
    public static async Task WriteAsync(Stream stream, Dr2ProtonFrame message, CancellationToken token)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, Options);
        if (payload.Length > MaximumPayload) throw new InvalidDataException("DR2 relay frame is too large.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, payload.Length);
        await stream.WriteAsync(header, token);
        await stream.WriteAsync(payload, token);
    }
    public static async Task<Dr2ProtonFrame> ReadAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token);
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length is <= 0 or > MaximumPayload) throw new InvalidDataException("Invalid DR2 relay frame length.");
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, token);
        var result = JsonSerializer.Deserialize<Dr2ProtonFrame>(bytes, Options)
            ?? throw new InvalidDataException("Empty DR2 relay frame.");
        if (result.Version != 1 || result.GameId != "dr2") throw new InvalidDataException("Unexpected DR2 relay identity or version.");
        return result;
    }
}

// Receipt age bounds all supplemental data; vehicle data also belongs to the
// UDP engine fingerprint that requested it. Missing/stale data stays unavailable.
internal sealed class Dr2ProtonSnapshotCache(Func<long>? clock = null)
{
    private readonly Func<long> now = clock ?? (() => Environment.TickCount64);
    private readonly object gate = new();
    private Dr2ProtonFrame? snapshot;
    private long received;
    public void Update(Dr2ProtonFrame? value) { lock (gate) { snapshot = value; received = now(); } }
    public Dr2ProtonFrame? Current
    {
        get { lock (gate) return now() - received is >= 0 and < 250 ? snapshot : null; }
    }
    public Dr2VehicleTelemetry? Vehicle(float idle, float maximum) => Current is { } frame &&
        frame.Idle == idle && frame.Maximum == maximum ? frame.Vehicle : null;
}
