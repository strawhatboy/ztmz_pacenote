using System;
using System.Threading.Tasks;

namespace ZTMZ.PacenoteTool.Core;

internal sealed class ExternalPacenoteSession
{
    private readonly object _stateLock = new();
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private Task _worker = Task.CompletedTask;
    private Task _liveWorker = Task.CompletedTask;
    private Action<float?> _latestSample;
    private bool _dispatching;
    private float? _seek;
    private volatile TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _started;
    private string _trackName;

    public bool IsStarted => _started;
    public Task<bool> Ready => _ready.Task;

    public bool InvalidateIfTrackChanged(string trackName)
    {
        lock (_stateLock)
        {
            if (!_started || _trackName == trackName) return false;
            Reset();
            return true;
        }
    }

    public void Reset()
    {
        lock (_stateLock)
        {
            var previous = _ready;
            _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _started = false;
            _liveWorker = Task.CompletedTask;
            _dispatching = false;
            _latestSample = null;
            _seek = null;
            previous.TrySetResult(false);
        }
    }

    public Task<bool> PrepareAsync(string trackName, Action load, Action finish)
    {
        lock (_stateLock)
        {
            if (_started) return Task.FromResult(false);
            _started = true;
            _trackName = trackName;
            var stage = _ready;

            // The queue belongs to one ProfileManager. Let any in-flight load or
            // playback finish before replacing it, without blocking the reader.
            var preparation = _worker.ContinueWith(_ =>
            {
                try
                {
                    if (stage != _ready) return false;
                    load();
                    if (stage != _ready) return false;
                    finish();
                    lock (_stateLock) return stage == _ready && stage.TrySetResult(true);
                }
                catch
                {
                    lock (_stateLock)
                    {
                        if (stage == _ready) Reset();
                    }
                    throw;
                }
            }, TaskScheduler.Default);
            _worker = preparation;
            return preparation;
        }
    }

    public void Seek(float distance)
    {
        lock (_stateLock)
        {
            _latestSample = null;
            _seek = distance;
        }
    }

    public Task DispatchLiveAsync(Task<bool> stage, Func<Task> dispatch)
    {
        lock (_stateLock)
        {
            if (stage != Ready) return Task.CompletedTask;
            // Keep individual calls in arrival order even when a later clip is
            // already cached. A stage reset starts a new, independent queue.
            return _liveWorker = _liveWorker.ContinueWith(
                _ => stage == Ready ? dispatch() : Task.CompletedTask,
                TaskScheduler.Default).Unwrap();
        }
    }

    public Task DispatchAsync(Task<bool> stage, Action<float?> checkAndPlay)
    {
        lock (_stateLock)
        {
            if (stage != Ready || !stage.IsCompletedSuccessfully || !stage.Result) return Task.CompletedTask;
            // While playback is busy only the newest position matters. The seek
            // survives intervening samples and applies before the next marker check.
            _latestSample = checkAndPlay;
            if (!_dispatching)
            {
                _dispatching = true;
                _worker = Task.Run(() => DispatchSamples(stage));
            }
            return _worker;
        }
    }

    private void DispatchSamples(Task<bool> stage)
    {
        while (true)
        {
            Action<float?> sample;
            float? seek;
            lock (_stateLock)
            {
                if (stage != Ready) return;
                if (_latestSample == null)
                {
                    _dispatching = false;
                    return;
                }
                sample = _latestSample;
                seek = _seek;
                _latestSample = null;
                _seek = null;
            }

            try { sample(seek); }
            catch (Exception error) { Logger.Error(error, "Failed to play a distance pacenote."); }
        }
    }
}
