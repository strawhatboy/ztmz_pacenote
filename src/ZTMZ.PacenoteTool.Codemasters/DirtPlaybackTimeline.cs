using System;

namespace ZTMZ.PacenoteTool.Codemasters;

// DiRT has no replay flag in the telemetry we consume. Follow the reported
// position and stage clock while a stage is active.
internal struct DirtPlaybackTimeline
{
    internal const float CarLength = 5f;
    private readonly record struct Sample(long Tick, float? Clock, float Distance, float Speed, bool Paused);
    private Sample? _previous;
    private float _travel, _expectedTravel, _clockGain;
    private bool _fastForward;
    public bool IsSeeking { get; private set; }

    public void Observe(long now, float? seconds, float distance, float speedKmh, bool onGrid, bool paused)
    {
        var current = new Sample(now, seconds, distance, Math.Abs(speedKmh) / 3.6f, paused);
        if (onGrid || _previous is not { } last)
        {
            this = default;
            _previous = current;
            return;
        }

        // One cached Proton snapshot can span several polls. Count the entire
        // interval to the next update and stay quiet on repeated rewind frames.
        if (last.Distance == distance && last.Clock == seconds && last.Paused == paused) return;
        _previous = current;
        var delta = distance - last.Distance;
        var elapsed = last.Paused ? 0 : (now - last.Tick) / 1000f;
        var expected = Math.Max(last.Speed, current.Speed) * elapsed;
        var clockDelta = seconds - last.Clock;
        // Allow a car length for timing/position reads from different physics
        // frames. A penalty alone changes the clock, reversing changes only
        // the direction of travel. Neither is a rewind.
        if (Math.Abs(delta) > expected + CarLength || (delta < 0 && clockDelta < 0))
        {
            IsSeeking = true;
            _fastForward = false;
            _travel = _expectedTravel = _clockGain = 0;
            return;
        }

        // At high poll rates even fast-forward advances by small steps. Require
        // both position and clock to gain a car length over real time. Discard
        // drift after two lengths of ordinary driving.
        if (paused || last.Paused || delta < 0 || !clockDelta.HasValue)
        {
            _fastForward = false;
            _travel = _expectedTravel = _clockGain = 0;
        }
        else
        {
            _travel += delta;
            _expectedTravel += expected;
            _clockGain += clockDelta.Value - elapsed;
            var accelerated = _travel - _expectedTravel > CarLength && _clockGain * current.Speed > CarLength;
            if (accelerated || _expectedTravel >= 2 * CarLength)
            {
                _fastForward = accelerated;
                _travel = _expectedTravel = _clockGain = 0;
            }
        }
        IsSeeking = _fastForward;
    }
}
