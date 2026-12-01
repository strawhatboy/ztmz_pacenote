using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    public static readonly ProtonGameIdentity Game = ProtonGameCatalog.DirtRally2;
    public static string RelayPath => Path.Combine(
        GameProviderFiles.GetDirectory(typeof(DirtRally2).Assembly),
        "DR2Proton", "ZTMZ.Dr2.ProtonRelay.exe");
    private const int MaximumPayload = 65536;
    public static Task WriteAsync(Stream stream, Dr2ProtonFrame message, CancellationToken token) =>
        ProtonJsonFraming.WriteAsync(stream, message, MaximumPayload, Dr2ProtonJson.Default.Dr2ProtonFrame, token);

    public static async Task<Dr2ProtonFrame> ReadAsync(Stream stream, CancellationToken token)
    {
        var result = await ProtonJsonFraming.ReadAsync<Dr2ProtonFrame>(stream, MaximumPayload, Dr2ProtonJson.Default.Dr2ProtonFrame, token).ConfigureAwait(false);
        if (result.Version != 1 || result.GameId != "dr2") throw new InvalidDataException("Unexpected DR2 relay identity or version.");
        return result;
    }
}

// Receipt age bounds all supplemental data; vehicle data also belongs to the
// UDP engine fingerprint that requested it. Missing/stale data stays unavailable.
internal sealed class Dr2ProtonSnapshotCache(Func<long>? clock = null, int pollInterval = 50)
{
    private readonly Func<long> now = clock ?? (() => Environment.TickCount64);
    private readonly int maximumAge = Math.Max(250, 2 * pollInterval);
    private readonly object gate = new();
    private Dr2ProtonFrame? snapshot;
    private long received;
    public void Update(Dr2ProtonFrame? value) { lock (gate) { snapshot = value; received = now(); } }
    public Dr2ProtonFrame? Current
    {
        get { lock (gate) { var age = now() - received; return age >= 0 && age < maximumAge ? snapshot : null; } }
    }
    public Dr2VehicleTelemetry? Vehicle(float idle, float maximum) => Current is { } frame &&
        frame.Idle == idle && frame.Maximum == maximum ? frame.Vehicle : null;
}

[JsonSourceGenerationOptions(IncludeFields = true, MaxDepth = 24)]
[JsonSerializable(typeof(Dr2ProtonFrame))]
internal partial class Dr2ProtonJson : JsonSerializerContext { }
