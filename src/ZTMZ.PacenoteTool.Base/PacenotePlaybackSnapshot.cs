using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace ZTMZ.PacenoteTool.Base;

/// <summary>
/// Immutable description of the most recently dispatched pacenote call.
/// </summary>
public sealed record PacenotePlaybackSnapshot(
    float? Distance,
    IReadOnlyList<PacenotePlaybackToken> Tokens,
    DateTimeOffset DispatchedAtUtc,
    string Source,
    string ScriptPath,
    string StageId)
{
    // Use an identity rather than a formatted timestamp: managed Lua's default
    // DateTimeOffset formatting drops fractions of a second.
    public string DispatchId { get; init; } = Guid.NewGuid().ToString("N");
    public string GroupId { get; init; } = string.Empty;

    // Keep older, flat snapshots unchanged on the dashboard wire.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GroupedModifiers { get; init; }

    public static readonly PacenotePlaybackSnapshot Empty = new(
        null,
        Array.Empty<PacenotePlaybackToken>(),
        DateTimeOffset.MinValue,
        string.Empty,
        string.Empty,
        string.Empty) { DispatchId = string.Empty };

    public static PacenotePlaybackSnapshot FromRecord(
        PacenoteRecord record,
        string source,
        string scriptPath = "",
        string stageId = "")
    {
        var grouped = source == "script" && record.GroupedModifiers;
        return new PacenotePlaybackSnapshot(
            record.Distance,
            record.Pacenotes
                .Select(note => new PacenotePlaybackToken(
                    note.Note,
                    note.Modifiers.ToArray()) { IsPrefix = grouped && note.IsPrefix })
                .ToArray(),
            DateTimeOffset.UtcNow,
            source,
            scriptPath ?? string.Empty,
            stageId ?? string.Empty) { GroupedModifiers = grouped };
    }
}

public sealed record PacenotePlaybackToken(
    string Token,
    IReadOnlyList<string> Modifiers)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsPrefix { get; init; }
}
