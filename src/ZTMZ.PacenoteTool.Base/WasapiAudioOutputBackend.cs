#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ZTMZ.PacenoteTool.Base;

[SupportedOSPlatform("windows")]
public sealed class WasapiAudioOutputBackend : IAudioOutputBackend
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly MMDeviceEnumerator deviceEnumerator;
    private readonly MMDevice device;
    private WasapiPlayer player;
    private int isDisposed;
    private sealed record PlaybackFailure(DateTimeOffset Time, string Message);
    private volatile PlaybackFailure? failure;

    public WasapiAudioOutputBackend(string deviceId, int desiredLatencyMilliseconds)
    {
        deviceEnumerator = new MMDeviceEnumerator();
        try
        {
            device = string.IsNullOrWhiteSpace(deviceId)
                ? deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)
                : deviceEnumerator.GetDevice(deviceId);
            DeviceId = device.ID;
            DeviceName = device.FriendlyName;
            LatencyMilliseconds = desiredLatencyMilliseconds;
            player = CreatePlayer(polling: false);
        }
        catch
        {
            device?.Dispose();
            deviceEnumerator.Dispose();
            throw;
        }
    }

    public string DeviceId { get; }

    public string DeviceName { get; }

    public int LatencyMilliseconds { get; }

    public bool IsActive => Volatile.Read(ref isDisposed) == 0 && failure == null &&
                            player.PlaybackState == PlaybackState.Playing;

    public DateTimeOffset? LastErrorUtc => failure?.Time;

    public string LastError => failure?.Message ?? string.Empty;

    private WasapiPlayer CreatePlayer(bool polling)
    {
        var builder = new WasapiPlayerBuilder()
            .WithDevice(device)
            .WithSharedMode()
            .WithLatency(LatencyMilliseconds)
            .WithCategory(AudioStreamCategory.Media)
            .WithMmcssThreadPriority("Audio");
        return (polling ? builder.WithPollingSync() : builder.WithEventSync()).Build();
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs args)
    {
        // The mixer continuously supplies frames, even between calls. A stop
        // outside disposal is unexpected. Reopening belongs to the device monitor.
        if (Volatile.Read(ref isDisposed) != 0) return;
        var message = args.Exception is { } e
            ? $"{e.GetType().Name} (0x{e.HResult:X8}): {e.Message}"
            : "WASAPI playback stopped unexpectedly.";
        failure = new(DateTimeOffset.UtcNow, message);
        Logger.Warn("WASAPI output stopped on {0}: {1}", DeviceName, message);
    }

    public void Start(ISampleProvider source)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref isDisposed) != 0, this);

        try
        {
            player.Init(source);
        }
        catch (Exception exception) when (exception is COMException or NotSupportedException)
        {
            // Retry initialization once on this same endpoint. Avoid relying on
            // event callbacks and on the driver accepting the mixer's sample rate.
            Logger.Warn(exception, "WASAPI initialization failed on {0}. Retrying with polling.", DeviceName);
            player.Dispose();
            player = CreatePlayer(polling: true);
            var rate = player.DeviceMixFormat.SampleRate;
            player.Init(rate == source.WaveFormat.SampleRate
                ? source
                : new WdlResamplingSampleProvider(source, rate));
        }
        player.PlaybackStopped += OnPlaybackStopped;
        TryDisableWindowsDucking();
        player.Play();
        try
        {
            Logger.Info("Started WASAPI output on {0}. Source {1}, stream {2}, device {3}, latency {4} ms.",
                DeviceName, source.WaveFormat, player.OutputWaveFormat, player.DeviceMixFormat, player.LatencyMilliseconds);
            if (player.IsMuted || player.Volume == 0)
                Logger.Warn("Windows volume mixer has muted ZTMZ or set its volume to zero on {0}.", DeviceName);
        }
        catch (Exception exception)
        {
            Logger.Debug(exception, "Audio session diagnostics unavailable.");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, 1) != 0)
        {
            return;
        }

        player.PlaybackStopped -= OnPlaybackStopped;
        try { player.Dispose(); }
        finally
        {
            device.Dispose();
            deviceEnumerator.Dispose();
        }
    }

    private void TryDisableWindowsDucking()
    {
        try
        {
            // MMDevice owns and caches both objects. WasapiPlayer.SessionVolume
            // needs the same manager for the mixer check after Play().
            device.AudioSessionManager.AudioSessionControl.SetDuckingPreference(true);
        }
        catch (Exception exception)
        {
            // The Media category remains the primary protection. Older drivers may not expose
            // session ducking control, so failure here must not prevent pacenote playback.
            Logger.Warn(exception, "Could not opt the audio session out of Windows ducking.");
        }
    }
}
