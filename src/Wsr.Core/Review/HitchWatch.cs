using Wsr.Core.Model;

namespace Wsr.Core.Review;

/// <summary>What this app did in about one second. Milliseconds.</summary>
/// <param name="Until">On our steady clock.</param>
/// <param name="LongestStep">Of the thread that reads the game and paints.</param>
/// <param name="Painting">All paints together.</param>
/// <param name="Files">The background thread.</param>
/// <param name="CleanUp">Everything of ours stood still for it.</param>
/// <param name="Processor">What the whole app really used of the processor.</param>
public readonly record struct OwnSecond(double Until, float LongestStep, float Painting, float Files, float CleanUp, float Processor);

/// <summary>
/// Finds the moments in which the game did not run smoothly, and what this app did then. Belongs to the race thread: per frame
/// it compares two clocks, once a second it looks at the last half minute, and it keeps one minute of our own work.
/// iRacing tells its pictures per second as a mean over a second, so very short hitches stay unseen there.
/// </summary>
public sealed class HitchWatch
{
    private const int Seconds = 60, Rates = 30, Enough = 12, Most = 100, Places = 20;
    /// <summary>A rate this far under the usual one is a hitch, at a place of the lap that is seen for the first time only this far under it. And it must be so many times more than the rate changes anyway.</summary>
    private const float Drop = 0.12f, DropAtNewPlace = 0.3f, Changes = 4;
    /// <summary>Page faults per second, and seconds the clock of the game is off.</summary>
    private const float ManyFaults = 50, OutOfStep = 0.1f;
    /// <summary>Seconds. The game stood for longer than Stood; longer than Paused is no hitch but the driver.</summary>
    private const double Stood = 0.08, Paused = 3;
    private readonly float[] _rates = new float[Rates];
    /// <summary>Usual rate by twentieths of the lap: past the grandstands every game is slower, lap after lap.</summary>
    private readonly float[] _here = new float[Places];
    private readonly OwnSecond[] _own = new OwnSecond[Seconds];
    private readonly List<(Hitch Hitch, double At)> _hitches = [];
    private double _clock = double.NaN, _time, _nextSecond, _watched;
    private float _faults, _skew = float.NaN;
    private int _rateCount, _ownCount, _looks, _judged, _more;
    private bool _troubled;

    /// <summary>What was seen so far in this session, null while that is too little to say anything.</summary>
    public SmoothnessReport? Report => _watched < 60 ? null : new((float)(_watched / 60), [.. _hitches.Take(_judged).Select(found => found.Hitch)], _more);

    /// <summary>Another session begins.</summary>
    /// <param name="sameTrack">What the game manages at every place of the lap is known already.</param>
    public void Begin(bool sameTrack = false)
    {
        if (!sameTrack) Array.Clear(_here);
        _hitches.Clear();
        (_watched, _judged, _more) = (0, 0, 0);
        Rest();
    }

    /// <summary>With every frame. True when a hitch has just begun: then somebody should ask Windows how full the memory is.</summary>
    public bool Look(Frame frame)
    {
        // In the garage, in a replay and while the car stands nobody sees a hitch, and the games do other things there.
        if (!frame.HasPlayer || !frame.Player.Driving || frame.Player.InReplay || !(frame.Player.Speed > 5))
        {
            Rest();
            return false;
        }
        var (passed, moved) = (frame.Clock - _clock, frame.SessionTime - _time);
        (_clock, _time) = (frame.Clock, frame.SessionTime);
        if (double.IsNaN(passed))
        {
            _nextSecond = frame.Clock + 1;
            return false;
        }
        _watched += Math.Clamp(passed, 0, 1);
        if (frame.Sim == Sim.IRacing) return frame.Clock >= _nextSecond && LookAtNumbers(frame);
        if (!(passed - moved is > Stood and < Paused) || moved < 0) return false;
        Open(frame, float.NaN, float.NaN, (float)(passed - moved));
        return true;
    }

    /// <summary>Once per second: what this app did in it.</summary>
    public void Note(in OwnSecond second)
    {
        _own[_ownCount++ % Seconds] = second;
        // Only now the second in which it happened is complete.
        for (; _judged < _hitches.Count && _hitches[_judged].At <= second.Until; _judged++)
        {
            var (work, longest) = OursAround(_hitches[_judged].At);
            _hitches[_judged] = (_hitches[_judged].Hitch with { Own = work, OwnMs = longest }, _hitches[_judged].At);
        }
    }

    /// <summary>What Windows says about the newest hitch.</summary>
    public void Note(int memory, string program)
    {
        if (_hitches.Count > 0) _hitches[^1] = (_hitches[^1].Hitch with { Memory = memory, Program = program }, _hitches[^1].At);
    }

    private void Rest() => (_clock, _rateCount, _looks, _skew, _troubled) = (double.NaN, 0, 0, float.NaN, false);

    private bool LookAtNumbers(Frame frame)
    {
        _nextSecond = frame.Clock + 1;
        var machine = frame.Machine;
        ref var here = ref _here[(int)(Math.Clamp(frame.PlayerCar.LapFraction, 0, 0.999f) * Places)];
        var (usual, limit) = Usual(here);
        // On the first metres out of the pits a game still loads a lot.
        var trouble = ++_looks > Enough && (machine.FrameRate < limit || machine.PageFaults > Math.Max(ManyFaults, _faults * 10) || MathF.Abs(machine.ClockSkew - _skew) > OutOfStep);
        if (machine.FrameRate > 0)
        {
            _rates[_rateCount++ % Rates] = machine.FrameRate;
            here += (machine.FrameRate - here) / (here > 0 ? 5 : 1);
        }
        if (machine.PageFaults >= 0) _faults += (machine.PageFaults - _faults) / Rates;
        _skew = machine.ClockSkew;
        // A dip of three seconds is one hitch.
        var begins = trouble && !_troubled;
        _troubled = trouble;
        if (begins) Open(frame, machine.FrameRate, usual, float.NaN);
        return begins;
    }

    /// <summary>The middle rate of the last half minute, and what counts as a drop from it.</summary>
    /// <param name="here">Usual rate at this place of the lap, 0 when it was never seen before.</param>
    private (float Usual, float Limit) Usual(float here)
    {
        var count = Math.Min(_rateCount, Rates);
        if (count < Enough) return (float.NaN, float.NaN);
        Span<float> sorted = stackalloc float[Rates];
        _rates.AsSpan(0, count).CopyTo(sorted);
        sorted[..count].Sort();
        var middle = sorted[count / 2];
        // How much the rate changes from one second to the next: the place where the ring begins does not matter for the middle one.
        for (var i = 0; i < count; i++) sorted[i] = MathF.Abs(_rates[i] - _rates[(i + 1) % count]);
        sorted[..count].Sort();
        var limit = here > 0 ? Math.Min(middle, here) * (1 - Drop) : middle * (1 - DropAtNewPlace);
        return (middle, Math.Min(limit, middle - (Changes * sorted[count / 2])));
    }

    private void Open(Frame frame, float rate, float usual, float stood)
    {
        if (_hitches.Count == Most)
        {
            _more++;
            return;
        }
        _hitches.Add((new Hitch(Math.Max(1, frame.PlayerCar.Lap), rate, usual, stood, OwnWork.AsAlways, 0), frame.Clock));
    }

    /// <summary>The longest work of ours in the two seconds before: iRacing's number tells about a second that is over already.</summary>
    private (OwnWork Work, float Longest) OursAround(double clock)
    {
        const float longStep = 8, longCleanUp = 4, longSaving = 50, idle = 0.5f, tick = 16;
        var (step, painting, files, cleanUp, processor) = (0f, 0f, 0f, 0f, 0f);
        for (var i = Math.Max(0, _ownCount - 4); i < _ownCount; i++)
        {
            var second = _own[i % Seconds];
            if (second.Until < clock - 2) continue;
            (step, painting, files) = (Math.Max(step, second.LongestStep), Math.Max(painting, second.Painting), Math.Max(files, second.Files));
            (cleanUp, processor) = (Math.Max(cleanUp, second.CleanUp), Math.Max(processor, second.Processor));
        }
        var longest = Math.Max(Math.Max(step, files), cleanUp);
        if (step < longStep && cleanUp < longCleanUp && files < longSaving) return (longest < idle && processor < idle ? OwnWork.Asleep : OwnWork.AsAlways, longest);
        // Windows counts the processor in ticks of 16 ms. Whoever took much longer than what he used was waiting.
        if (longest > processor + tick) return (OwnWork.KeptWaiting, longest);
        return cleanUp >= longCleanUp ? (OwnWork.CleaningUp, cleanUp) : step >= longStep ? (painting >= step / 2 ? OwnWork.Drawing : OwnWork.Reading, step) : (OwnWork.Saving, files);
    }
}
