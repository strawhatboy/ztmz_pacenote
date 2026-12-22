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
        lock (_gate) return ++_generation;
    }

    public void TryStart(long request, Func<bool> alreadyRecording, Action start, Func<string> stop)
    {
        lock (_gate)
        {
            if (request != _generation || _stop != null || alreadyRecording()) return;
            start();
            _stop = stop;
        }
    }

    public string Stop()
    {
        lock (_gate)
        {
            // Invalidate any start that is still awaiting the WebSocket handshake.
            ++_generation;
            var stop = Interlocked.Exchange(ref _stop, null);
            return stop?.Invoke() ?? string.Empty;
        }
    }

    // OBS callbacks may run while the calling thread is waiting for an OBS response.
    public void Release() => Interlocked.Exchange(ref _stop, null);
}
