using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>The compound of every car.</summary>
public sealed partial class TyreBook
{
    /// <summary>Seconds. A compound number that does not hold for so long is a flicker; one that changes so soon after a stop was changed in it.</summary>
    private const double Flicker = 5, StillTheStop = 20;
    private readonly Fitted[] _cars = new Fitted[Frame.MaxCars];

    /// <summary>
    /// The compound of a car, see <see cref="TyreMark"/>. iRacing's number alone is not proof: it is accepted when it changed
    /// during a stop, or when the pace fits. In a recorded race three cars showed wets for hours at full dry pace.
    /// </summary>
    public char Mark(int car) => (uint)car < (uint)_cars.Length ? _cars[car].Mark : TyreMark.Unknown;

    public TyreKind Kind(int car) => TyreMark.KindOf(Mark(car));

    /// <summary>Laps on the current tyres of any car, assuming new tyres at every real stop. -1 when unknown.</summary>
    public int LapsOf(int car) => (uint)car < (uint)_cars.Length && Frame.Cars[car].InWorld && Race.Pits[car].TyresFrom is >= 0 and var from ? Math.Max(0, Frame.Cars[car].LapsCompleted - from) : -1;

    private struct Fitted
    {
        /// <summary>The compound we believe in. Doubted = nobody has seen it being fitted.</summary>
        public char Mark;
        public bool Doubted;
        /// <summary>What the game shows, without flickers, and what it showed before the car came in.</summary>
        public Steady<char> Shown;
        public char Outside;
        public double LeftAt, StopUntil;
        public int Laps, Against;
    }

    private void Judge(int car, ref Fitted fitted)
    {
        ref readonly var sample = ref Frame.Cars[car];
        if (!sample.InWorld || sample.Tyre == TyreMark.Unknown) return;
        if (Live)
        {
            fitted.Mark = sample.Tyre;
            return;
        }
        var pits = Race.Pits[car];
        fitted.Shown.Take(sample.Tyre, Race.Now, Flicker, out _);
        // Until the green flag everybody shows what he will start on. Who is first seen later has to prove it.
        if (fitted.Mark == TyreMark.Unknown || Race.Session is { IsRace: true, Phase: < SessionPhase.Racing }) (fitted.Mark, fitted.Doubted, fitted.LeftAt) = (fitted.Shown.Value, Race.Session is { IsRace: true, SawStart: false, Racing: true }, pits.LeftAt);
        if (!pits.LeftAt.Equals(fitted.LeftAt))
        {
            fitted.LeftAt = pits.LeftAt;
            if (!double.IsNaN(pits.LeftAt))
            {
                fitted.StopUntil = Race.Now + StillTheStop;
                // It already showed something else before the stop: is that a lie still, or the truth since now?
                fitted.Doubted |= fitted.Shown.Value != fitted.Mark && pits.TyresFrom == pits.StintFrom;
            }
        }
        if (Race.Now < fitted.StopUntil)
        {
            if (fitted.Shown.Value != fitted.Outside) (fitted.Mark, fitted.Doubted) = (fitted.Shown.Value, false);
        }
        else if (!pits.InLane && !pits.Unsure && !pits.Visiting) fitted.Outside = fitted.Shown.Value;
        if (fitted.Doubted && Race.Laps[car].All.Length != fitted.Laps) Test(car, ref fitted);
        fitted.Laps = Race.Laps[car].All.Length;
    }

    /// <summary>
    /// Compares a doubtful car with the rest of its class. Three laps in a row at the pace of the other kind, while the two
    /// kinds are clearly apart, say more than the number of the game.
    /// </summary>
    private void Test(int car, ref Fitted fitted)
    {
        const float near = 0.03f, apart = 0.05f;
        if (Race.Laps[car].All is not [.., { CountsForPace: true } lap]) return;
        var (dry, wet) = (PaceOf(car, TyreKind.Dry, lap.EndedAt), PaceOf(car, TyreKind.Wet, lap.EndedAt));
        // On a track that is nearly dry real wets are far too slow, whatever those cars do that show them.
        if (Frame.Weather.Wetness is 1 or 2) wet = dry * 1.1f;
        if (!(MathF.Abs((wet / dry) - 1) > apart)) return;
        var kind = MathF.Abs((lap.Time / dry) - 1) < near ? TyreKind.Dry : MathF.Abs((lap.Time / wet) - 1) < near ? TyreKind.Wet : TyreKind.Unknown;
        if (kind == TyreKind.Unknown) return;
        fitted.Against = kind == TyreMark.KindOf(fitted.Mark) ? 0 : fitted.Against + 1;
        if (fitted.Against < 3) return;
        (fitted.Mark, fitted.Doubted, fitted.Against) = (kind == TyreKind.Wet ? 'W' : 'D', false, 0);
    }

    /// <summary>The middle one of the newest laps of this class on this kind of tyre, NaN when nobody has just driven one.</summary>
    private float PaceOf(int car, TyreKind kind, double until)
    {
        Span<float> times = stackalloc float[Frame.MaxCars];
        var count = 0;
        for (var other = 0; other < Frame.CarCount; other++)
        {
            if (other == car || Kind(other) != kind || !Race.SameClass(car, other)) continue;
            if (Race.Laps[other].All is [.., { CountsForPace: true } lap] && until - lap.EndedAt < 300) times[count++] = lap.Time;
        }
        times[..count].Sort();
        return count == 0 ? float.NaN : times[count / 2];
    }
}
