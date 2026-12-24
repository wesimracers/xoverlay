using Wsr.Core.Model;

namespace Wsr.Core.Review;

/// <summary>What this app did in about one second, in milliseconds.</summary>
/// <param name="Until">On our steady clock, seconds.</param>
/// <param name="LongestStep">Of the thread that reads the game and paints.</param>
/// <param name="Painting">All paints together.</param>
/// <param name="Background">Files, learning and searches on the background thread.</param>
/// <param name="CleanUp">Everything of ours stood still for it.</param>
/// <param name="Processor">What the whole app really used of the processor, voices and internet included.</param>
public readonly record struct OwnSecond(double Until, float LongestStep, float Painting, float Background, float CleanUp, float Processor);

/// <summary>
/// Finds the moments in which the game did not run smoothly, and what this app did then. Belongs to the race thread: per frame
/// it compares two clocks, once a second it looks at the last half minute.
/// iRacing tells its pictures per second as a mean over a second, so very short hitches stay unseen there.
/// </summary>
public sealed class HitchWatch
{
    /// <summary>In looks, one per second. What comes again within SameTrouble belongs to the hitch before.</summary>
    private const int Rates = 30, Enough = 12, SameTrouble = 10;
    private const int Most = 100, Places = 20, OwnSeconds = 4;
    /// <summary>A rate this far under the usual one is a hitch; at a place of the lap that is seen for the first time only one this far under it. And it must be so many times more than what the rate changes anyway.</summary>
    private const float Drop = 0.12f, DropAtNewPlace = 0.3f, Changes = 4;
    /// <summary>Page faults per second, and seconds the clock of the game is off.</summary>
    private const float ManyFaults = 50, OutOfStep = 0.1f;
    /// <summary>Seconds. The game stood for longer than Stood; longer than Paused is no hitch but the driver.</summary>
    private const double Stood = 0.08, Paused = 3;
    private readonly float[] _rates = new float[Rates];
    /// <summary>The lowest usual rate in every twentieth of the lap, 0 = not seen yet: past the grandstands every game is slower, lap after lap.</summary>
    private readonly float[] _low = new float[Places];
    private readonly OwnSecond[] _own = new OwnSecond[OwnSeconds];
    private readonly List<(Hitch Hitch, double At)> _hitches = [];
    private double _clock = double.NaN, _time, _nextSecond, _watched;
    /// <summary>The rate at which the running dip is over, 0 when there is none.</summary>
    private float _back;
    private float _faults, _skew = float.NaN, _usualWork;
    private int _rateCount, _ownCount, _looks, _dipUntil, _sameUntil, _judged, _more;

    /// <summary>What was seen so far in this session, null while that is too little to say anything.</summary>
    public SmoothnessReport? Report => _watched < 60 ? null : new((float)(_watched / 60), [.. _hitches.Take(_judged).Select(found => found.Hitch)], _more);

    /// <summary>Another session begins.</summary>
    /// <param name="sameTrack">What the game manages at every place of the lap is known already.</param>
    public void Begin(bool sameTrack = false)
    {
        if (!sameTrack) Array.Clear(_low);
        _hitches.Clear();
        (_watched, _judged, _more) = (0, 0, 0);
        Rest();
    }

    /// <summary>With every frame. True when a hitch has just begun: then somebody should ask Windows how full the memory is.</summary>
    public bool Look(Frame frame)
    {
        // In the garage, in a replay and while the car stands nobody sees a hitch, and the games do other things there. With all
        // its cars and people the pit lane is slower in every game: a stop would be a hitch every time.
        if (!frame.HasPlayer || !frame.Player.Driving || frame.Player.InReplay || !(frame.Player.Speed > 5) || frame.PlayerCar.OnPitRoad)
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
        Open(frame, new Hitch(0, float.NaN, float.NaN, (float)(passed - moved), OwnWork.AsAlways, 0));
        return true;
    }

    /// <summary>Once per second: what this app did in it.</summary>
    public void Note(in OwnSecond second)
    {
        _own[_ownCount++ % OwnSeconds] = second;
        // Only now the second in which it happened is complete.
        for (; _judged < _hitches.Count && _hitches[_judged].At <= second.Until; _judged++)
        {
            var (hitch, at) = _hitches[_judged];
            var (work, longest) = OursAround(at);
            _hitches[_judged] = (hitch with { Own = work, OwnMs = longest }, at);
        }
        _usualWork += (second.Processor - _usualWork) / Rates;
    }

    /// <summary>What Windows says about the newest hitch, a second or two later. More may have come while it was asked: they get the same answer.</summary>
    public void Note(int memory, string program)
    {
        const double sameMoment = 3;
        for (var i = _hitches.Count - 1; i >= 0 && _hitches[i].Hitch.Memory == 0 && _hitches[^1].At - _hitches[i].At < sameMoment; i--)
            _hitches[i] = (_hitches[i].Hitch with { Memory = memory, Program = program }, _hitches[i].At);
    }

    private void Rest() => (_clock, _rateCount, _looks, _sameUntil, _skew, _back) = (double.NaN, 0, 0, 0, float.NaN, 0);

    private bool LookAtNumbers(Frame frame)
    {
        _nextSecond = frame.Clock + 1;
        var (rate, faults, skew) = (frame.Machine.FrameRate, frame.Machine.PageFaults, frame.Machine.ClockSkew);
        ref var low = ref _low[(int)(Math.Clamp(frame.PlayerCar.LapFraction, 0, 0.999f) * Places)];
        var (usual, limit) = Usual(low);
        _looks++;
        // A dip is over when the rate is back. One that stays is the new usual rate.
        if (rate >= _back || _looks > _dipUntil) _back = 0;
        var (drops, paging) = (_back == 0 && rate < limit, faults > Math.Max(ManyFaults, _faults * 10));
        if (drops) (_back, _dipUntil) = (limit, _looks + (Rates / 2));
        var isTrouble = drops || paging || MathF.Abs(skew - _skew) > OutOfStep;
        // On the first metres out of the pits a game still loads a lot.
        var begins = isTrouble && _looks > Math.Max(Enough, _sameUntil);
        if (isTrouble) _sameUntil = _looks + SameTrouble;
        if (rate > 0)
        {
            _rates[_rateCount++ % Rates] = rate;
            low = low > 0 && rate > low ? low + ((rate - low) / Places) : rate;
        }
        if (faults >= 0) _faults += (faults - _faults) / Rates;
        _skew = skew;
        if (begins) Open(frame, new Hitch(0, drops ? rate : float.NaN, usual, float.NaN, OwnWork.AsAlways, 0, Paging: paging));
        return begins;
    }

    /// <summary>The middle rate of the last half minute, and what counts as a drop from it.</summary>
    /// <param name="low">See <see cref="_low"/>.</param>
    private (float Usual, float Limit) Usual(float low)
    {
        var count = Math.Min(_rateCount, Rates);
        if (count < Enough) return (float.NaN, float.NaN);
        Span<float> sorted = stackalloc float[Rates];
        _rates.AsSpan(0, count).CopyTo(sorted);
        sorted[..count].Sort();
        var middle = sorted[count / 2];
        // How much it changes from one second to the next. That the ring begins somewhere does not matter for the middle one.
        for (var i = 0; i < count; i++) sorted[i] = MathF.Abs(_rates[i] - _rates[(i + 1) % count]);
        sorted[..count].Sort();
        var limit = low > 0 ? Math.Min(middle, low) * (1 - Drop) : middle * (1 - DropAtNewPlace);
        return (middle, Math.Min(limit, middle - (Changes * sorted[count / 2])));
    }

    private void Open(Frame frame, Hitch hitch)
    {
        if (_hitches.Count == Most) _more++;
        else _hitches.Add((hitch with { Lap = Math.Max(1, frame.PlayerCar.Lap) }, frame.Clock));
    }

    /// <summary>The longest work of ours in the two seconds before: iRacing's number tells about a second that is over already.</summary>
    private (OwnWork Work, float Longest) OursAround(double clock)
    {
        const float longStep = 8, longCleanUp = 4, longInBackground = 50, muchWork = 100, idle = 0.5f, tick = 16;
        var (step, painting, background, cleanUp, processor) = (0f, 0f, 0f, 0f, 0f);
        foreach (var second in _own.AsSpan(0, Math.Min(_ownCount, OwnSeconds)))
        {
            if (second.Until < clock - 2) continue;
            (step, painting, background) = (Math.Max(step, second.LongestStep), Math.Max(painting, second.Painting), Math.Max(background, second.Background));
            (cleanUp, processor) = (Math.Max(cleanUp, second.CleanUp), Math.Max(processor, second.Processor));
        }
        var longest = Math.Max(Math.Max(step, background), cleanUp);
        // Windows counts the processor in ticks of 16 ms. Whoever took much longer than what he used was waiting.
        if ((step >= longStep || cleanUp >= longCleanUp || background >= longInBackground) && longest > processor + tick) return (OwnWork.KeptWaiting, longest);
        if (cleanUp >= longCleanUp) return (OwnWork.CleaningUp, cleanUp);
        if (step >= longStep) return (painting >= step / 2 ? OwnWork.Drawing : OwnWork.Reading, step);
        if (background >= longInBackground) return (OwnWork.InBackground, background);
        // A voice, a page for the stream: other threads work too.
        if (processor >= Math.Max(muchWork, _usualWork * 2)) return (OwnWork.InBackground, processor);
        return (Math.Max(longest, painting) < idle && processor < idle ? OwnWork.Asleep : OwnWork.AsAlways, longest);
    }
}
