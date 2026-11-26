#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Base.Game;

/// <summary>Length-delimited JSON transport. Each protocol retains its own schema, version and size limit.</summary>
public static class ProtonJsonFraming
{
    public static async Task WriteAsync<T>(Stream stream, T message, int maximumPayload,
        JsonTypeInfo<T> typeInfo, CancellationToken token)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, typeInfo);
        if (payload.Length > maximumPayload) throw new InvalidDataException("Proton relay frame is too large.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, payload.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(payload, token).ConfigureAwait(false);
    }

    public static async Task<T> ReadAsync<T>(Stream stream, int maximumPayload,
        JsonTypeInfo<T> typeInfo, CancellationToken token) where T : class
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length <= 0 || length > maximumPayload) throw new InvalidDataException("Invalid Proton relay frame length.");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize(payload, typeInfo) ?? throw new InvalidDataException("Empty Proton relay frame.");
    }
}
