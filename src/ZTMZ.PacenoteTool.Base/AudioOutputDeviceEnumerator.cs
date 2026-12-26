using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;

namespace ZTMZ.PacenoteTool.Base;

public interface IAudioOutputDeviceEnumerator
{
    IReadOnlyList<AudioOutputDeviceInfo> EnumerateActiveRenderDevices();
}

public interface IAudioOutputDeviceChangeDetector
{
    bool RequiresPlaybackStopBeforeRefresh { get; }

    ValueTask<string> GetDeviceChangeFingerprintAsync(
        CancellationToken cancellationToken = default);
}

[SupportedOSPlatform("windows")]
public sealed class WasapiAudioOutputDeviceEnumerator :
    IAudioOutputDeviceEnumerator,
    IAudioOutputDeviceChangeDetector
{
    public bool RequiresPlaybackStopBeforeRefresh => false;

    public IReadOnlyList<AudioOutputDeviceInfo> EnumerateActiveRenderDevices()
    {
        return AudioOutputDeviceEnumerator.EnumerateActiveRenderDevices();
    }

    public ValueTask<string> GetDeviceChangeFingerprintAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(
            AudioOutputDeviceFingerprint.Create(EnumerateActiveRenderDevices()));
    }
}

public static class AudioOutputDeviceFingerprint
{
    public static string Create(IEnumerable<AudioOutputDeviceInfo> devices) =>
        string.Join(
            "\n",
            devices
                .OrderBy(device => device.Id, StringComparer.OrdinalIgnoreCase)
                .Select(device => $"{device.Id}\t{device.Name}\t{device.IsDefault}\t{device.DeviceFormat}"));
}

[SupportedOSPlatform("windows")]
public static class AudioOutputDeviceEnumerator
{
    public static IReadOnlyList<AudioOutputDeviceInfo> EnumerateActiveRenderDevices()
    {
        using var enumerator = new MMDeviceEnumerator();
        using var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);

        using var defaultDevice = enumerator.TryGetDefaultAudioEndpoint(
            DataFlow.Render, Role.Multimedia, out var endpoint) ? endpoint : null;
        var defaultDeviceId = defaultDevice?.ID;

        var count = devices.Count;
        var result = new List<AudioOutputDeviceInfo>(count);
        for (var i = 0; i < count; ++i)
        {
            // Each lookup allocates its own endpoint wrapper, even during the periodic health check.
            using var device = devices[i];
            var id = device.ID;
            result.Add(new AudioOutputDeviceInfo(
                id,
                device.FriendlyName,
                string.Equals(id, defaultDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                DeviceFormat = ReadDeviceFormat(device)
            });
        }

        return result
            .OrderByDescending(device => device.IsDefault)
            .ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static string ReadDeviceFormat(MMDevice device)
    {
        try
        {
            // Include the complete WAVEFORMATEXTENSIBLE, including the speaker mask.
            return device.Properties.TryGetValue<byte[]>(PropertyKeys.PKEY_AudioEngine_DeviceFormat, out var bytes)
                ? Convert.ToBase64String(bytes)
                : string.Empty;
        }
        catch (Exception exception)
        {
            // The format is optional. A driver refusing it must not hide other devices.
            NLog.LogManager.GetCurrentClassLogger().Debug(exception, "Cannot read the audio endpoint format.");
            return string.Empty;
        }
    }
}
