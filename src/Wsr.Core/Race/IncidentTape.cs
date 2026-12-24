namespace Wsr.Core.Race;

/// <summary>What can be told about the seconds around an incident: first ordinary driving, then what went wrong.</summary>
[Flags]
internal enum Signs : ushort
{
    None = 0, Brake = 1, Lift = 2, Power = 4, Kerb = 8, Floor = 16, Beside = 32,
    /// <summary>The driver came up to the bumper ahead and had to back off.</summary>
    Bumper = 64,
    Slide = 128, Off = 256, Contact = 512, Spin = 1024,
    /// <summary>Another car within 0.8 s, and a wind that is felt.</summary>
    Close = 2048, HeadWind = 4096, TailWind = 8192, SideWind = 16384,
}

/// <summary>A tenth of a second of the player's drive. Signs are everything seen in it, the numbers are from its beginning. Ahead and Behind = seconds to the next car on the track.</summary>
internal record struct Moment(double At, int Lap, float Place, float Speed, float Throttle, float Brake, float Slip, float Ahead, float Behind, float HeadWind, float SideWind, Signs Signs)
{
    public static readonly Moment Unknown = new(double.NaN, -1, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, Signs.None);
}

/// <summary>The last minute of the player, so that an incident can be told from its beginning.</summary>
internal sealed class IncidentTape
{
    /// <summary>Most words for what came before, and as many for what came after.</summary>
    private const int Length = 600, MostWords = 8;
    /// <summary>Seconds.</summary>
    private const double Step = 0.0999, SameSign = 0.7, Lost = 1.5, Before = 10;
    private static readonly (Signs Sign, string Word)[] Words =
    [
        (Signs.Brake, "brake"), (Signs.Lift, "lift"), (Signs.Power, "throttle"), (Signs.Kerb, "kerb"), (Signs.Floor, "floor"), (Signs.Beside, "car beside"), (Signs.Bumper, "close to the car ahead"),
        (Signs.Slide, "slide"), (Signs.Off, "off track"), (Signs.Contact, "contact"), (Signs.Spin, "spin"),
    ];
    private readonly Moment[] _moments = new Moment[Length];
    private int _count;

    public void Clear() => _count = 0;

    public void Note(in Moment now)
    {
        if (_count > 0 && now.At - _moments[(_count - 1) % Length].At is >= 0 and < Step)
        {
            ref var running = ref _moments[(_count - 1) % Length];
            running.Signs |= now.Signs;
            running.Slip = float.MaxMagnitudeNumber(running.Slip, now.Slip);
        }
        else _moments[_count++ % Length] = now;
    }

    /// <summary>Something that is only known afterwards.</summary>
    public void Mark(double at, Signs sign, float slip = float.NaN)
    {
        if (Find(at) is not (>= 0 and var i)) return;
        _moments[i].Signs |= sign;
        _moments[i].Slip = float.MaxMagnitudeNumber(_moments[i].Slip, slip);
    }

    public Moment At(double time) => Find(time) is >= 0 and var i ? _moments[i] : Moment.Unknown;

    /// <summary>NaN when it was never known: a car that hardly moves has no slip angle.</summary>
    public float LargestSlip(double from, double until)
    {
        var largest = float.NaN;
        for (var i = Math.Max(0, _count - Length); i < _count; i++)
        {
            ref readonly var moment = ref _moments[i % Length];
            if (moment.At >= from && moment.At <= until) largest = float.MaxNumber(largest, MathF.Abs(moment.Slip));
        }
        return largest;
    }

    /// <summary>Every sign seen in that time.</summary>
    public Signs Seen(double from, double until)
    {
        var signs = Signs.None;
        for (var i = Math.Max(0, _count - Length); i < _count; i++)
            if (_moments[i % Length].At > from - Step && _moments[i % Length].At <= until) signs |= _moments[i % Length].Signs;
        return signs;
    }

    /// <summary>What happened from ten seconds before an incident until its end, in order, in words. What goes on, or comes again and again, is said once.</summary>
    public string[] Chain(double began, double until)
    {
        var (words, before) = (new List<string>(), 0);
        Span<double> last = stackalloc double[Words.Length];
        last.Fill(double.NegativeInfinity);
        for (var i = Math.Max(0, _count - Length); i < _count; i++)
        {
            ref readonly var moment = ref _moments[i % Length];
            if (moment.At < began - Before || moment.At > until) continue;
            for (var word = 0; word < Words.Length; word++)
            {
                if ((moment.Signs & Words[word].Sign) == 0) continue;
                if (moment.At - last[word] > SameSign && (words.Count == 0 || words[^1] != Words[word].Word)) words.Add(Words[word].Word);
                last[word] = moment.At;
            }
            if (moment.At <= began) before = words.Count;
        }
        return [.. words[Math.Max(0, before - MostWords)..Math.Min(words.Count, before + MostWords)]];
    }

    /// <summary>The moment that was running at that time, the oldest one when it is too long ago, -1 when the car was not on the track then.</summary>
    private int Find(double time)
    {
        for (var i = _count - 1; i >= Math.Max(0, _count - Length); i--)
            if (_moments[i % Length].At <= time || i == Math.Max(0, _count - Length)) return time - _moments[i % Length].At < Lost ? i % Length : -1;
        return -1;
    }
}
