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
    public int Version { get; init; } = 2;
    public string GameId { get; init; } = "dr2";
    public string? Token { get; init; }
    public string? Error { get; init; }
    public bool Verified { get; init; }
    public Dr2StartLightsSnapshot? Lights { get; init; }
    public Dr1Frame? Dr1 { get; init; }
    public Dr2RaceStateSnapshot? Race { get; init; }
    public ulong IdentityRecord { get; init; }
    public Dr2StageIdentity? Identity { get; init; }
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

    public static Task<Dr2ProtonFrame> ReadAsync(Stream stream, CancellationToken token) => ReadAsync(stream, token, Game.Id);

    public static async Task<Dr2ProtonFrame> ReadAsync(Stream stream, CancellationToken token, string gameId)
    {
        var result = await ProtonJsonFraming.ReadAsync<Dr2ProtonFrame>(stream, MaximumPayload, Dr2ProtonJson.Default.Dr2ProtonFrame, token).ConfigureAwait(false);
        if (result.Version != 2 || result.GameId != gameId) throw new InvalidDataException("Unexpected DiRT relay identity or version.");
        return result;
    }
}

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
}

[JsonSourceGenerationOptions(IncludeFields = true, MaxDepth = 24)]
[JsonSerializable(typeof(Dr2ProtonFrame))]
internal partial class Dr2ProtonJson : JsonSerializerContext { }
