#nullable enable
using System;
using System.Threading;

namespace ZTMZ.PacenoteTool.Base;

// OBS has a single recorder shared with the user and other applications.
// Only a successful StartRecord gives this stage a recording it may stop.
internal sealed class ObsRecordingSession
{
    private readonly object _gate = new();
    private long _generation;
    private Func<string>? _stop;

    public bool IsRecording => Volatile.Read(ref _stop) != null;

    public long Begin()
    {
        lock (_gate) return Interlocked.Increment(ref _generation);
    }

    public void TryStart(long request, Func<bool> alreadyRecording, Action start, Func<string> stop)
    {
        lock (_gate)
        {
            if (request != Volatile.Read(ref _generation) || _stop != null || alreadyRecording()) return;
            // A disconnect can also occur while querying the external recorder.
            if (request != Volatile.Read(ref _generation)) return;
            start();
            Volatile.Write(ref _stop, stop);
            // A stop/disconnect can arrive on the callback thread inside StartRecord.
            // Never retain a stop delegate for a recording we no longer own.
            if (request != Volatile.Read(ref _generation)) _stop = null;
        }
    }

    public string Stop()
    {
        lock (_gate)
        {
            // Invalidate any start that is still awaiting the WebSocket handshake.
            Interlocked.Increment(ref _generation);
            var stop = Interlocked.Exchange(ref _stop, null);
            return stop?.Invoke() ?? string.Empty;
        }
    }

    // OBS callbacks may run while the calling thread is waiting for an OBS response.
    public void Release()
    {
        Interlocked.Increment(ref _generation);
        Interlocked.Exchange(ref _stop, null);
    }
}
