using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What happened to the driver on one track in one class, and the drives that belong to it: only with them "often" means anything.</summary>
/// <param name="Visits">Sessions this rests on.</param>
/// <param name="Seconds">Time spent in each part of the lap.</param>
/// <param name="Passes">For each part: how often he drove through it, then how often under each <see cref="Condition"/>.</param>
internal sealed record IncidentDocument(IncidentRecord[] Records, int Visits, float[] Seconds, int[] Passes) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(IncidentDocument))]
internal sealed partial class IncidentJson : JsonSerializerContext;

/// <summary>
/// Finds places where things keep happening to the driver, over all sessions, and what these moments have in common compared
/// with all his other passes there. Few cases prove little: every place carries the chance that it is only luck.
/// </summary>
internal sealed class IncidentPlaces(RaceState race)
{
    private const int Parts = 50, Kinds = (int)Condition.FloorContact + 1, MostRecords = 200, MostSpots = 5;
    /// <summary>Other passes through a place without which nothing can be compared, and incidents that must share a condition.</summary>
    private const int EnoughPasses = 20, EnoughShared = 3;
    /// <summary>Seconds before the place from which on it is announced, and laps on which that happens.</summary>
    private const float AheadOfTime = 10;
    private const int WarnedLaps = 2;
    /// <summary>Widths of a place as a share of the lap time.</summary>
    private static readonly float[] Widths = [0.005f, 0.01f, 0.02f];

    private readonly float[] _seconds = new float[Parts];
    private readonly int[] _passes = new int[Parts * Kinds], _latest = new int[Parts];
    private KnowledgeKey? _key;
    private IncidentRecord[] _learned = [];
    private int _visits, _part, _passing;
    private bool _whole, _driven;
    private double _at;
    private Warning[] _warnings = [];

    /// <summary>The number of this session, counted for this track and class.</summary>
    public int Visit => _visits + 1;

    public void Clear()
    {
        (_key, _learned, _visits, _part, _whole, _driven, _warnings) = (null, [], 0, -1, false, false, []);
        Array.Clear(_seconds);
        Array.Clear(_passes);
        Array.Clear(_latest);
    }

    /// <summary>True when something was learned earlier.</summary>
    public bool Open(int me)
    {
        if (_key is not null || race.Info.Track.Key.Length == 0 || race.Info.Driver(me) is not { } driver) return false;
        _key = new KnowledgeKey("incidents", race.Info.Sim, race.Info.Track.Key, driver.ClassName.Length > 0 ? driver.ClassName : driver.CarPath);
        if (race.Knowledge.Load(_key.Value, IncidentJson.Default.IncidentDocument) is not { } document) return false;
        (_learned, _visits) = (document.Records, document.Visits);
        if (document.Seconds.Length == _seconds.Length) document.Seconds.CopyTo(_seconds, 0);
        if (document.Passes.Length == _passes.Length) document.Passes.CopyTo(_passes, 0);
        return _learned.Length > 0;
    }

    public void Store(IReadOnlyList<IncidentRecord> today)
    {
        if (_key is not { } key || (!_driven && today.Count == 0)) return;
        // A race taken up again from its recording has its first part in the store already.
        var before = _learned.Where(old => !today.Any(record => record.Lap == old.Lap && Apart(record.Fraction, old.Fraction) < 0.001f && Math.Abs(record.SessionTime - old.SessionTime) < 1));
        race.Knowledge.Save(key, new IncidentDocument([.. before.Concat(today).TakeLast(MostRecords)], Visit, [.. _seconds.Select(static seconds => MathF.Round(seconds, 1))], [.. _passes]) { GameBuild = race.Info.GameBuild }, IncidentJson.Default.IncidentDocument);
    }

    // ---- under which conditions ----

    /// <summary>What is special now, one bit for each <see cref="Condition"/>.</summary>
    /// <param name="signs">What was seen in the last two seconds.</param>
    public int ConditionsNow(int me, Signs signs, float ahead, float behind) => Lasting(me) | Passing(signs, ahead, behind);

    /// <summary>What stays the same for a lap.</summary>
    private int Lasting(int me)
    {
        var (weather, fuel, tread) = (race.Frame.Weather, race.Frame.Player.FuelFraction, WorstTread());
        var laps = TyreLaps(me);
        return Bit(weather.Wetness >= 4, Condition.Wet) | Bit(weather.Wetness is 2 or 3, Condition.Damp) | Bit(weather.TrackTemp < 18, Condition.ColdTrack) | Bit(weather.TrackTemp > 40, Condition.HotTrack)
            | Bit(float.IsNaN(tread) ? laps >= 15 : tread < 0.6f, Condition.WornTyres) | Bit(laps == 0, Condition.ColdTyres) | Bit(fuel > 0.7f, Condition.HeavyFuel) | Bit(fuel < 0.3f, Condition.LateInStint);
    }

    private int Passing(Signs signs, float ahead, float behind)
    {
        var (along, across) = (race.Weather.HeadWind, race.Weather.SideWind);
        return Bit(along > 4, Condition.HeadWind) | Bit(along < -4, Condition.TailWind) | Bit(MathF.Abs(across) > 4, Condition.SideWind) | Bit(ahead < 0.8f || behind < 0.8f || (signs & Signs.Beside) != 0, Condition.CloseTraffic)
            | Bit((signs & Signs.Kerb) != 0, Condition.Kerb) | Bit((signs & Signs.Floor) != 0, Condition.FloorContact);
    }

    private static int Bit(bool holds, Condition condition) => holds ? 1 << (int)condition : 0;

    /// <summary>Laps on these tyres before the running one, -1 when unknown.</summary>
    public int TyreLaps(int me) => race.Tyres.Laps >= 0 ? race.Tyres.Laps : race.Pits[me].TyresFrom is >= 0 and var from ? Math.Max(0, race.Frame.Cars[me].LapsCompleted - from) : -1;

    public float WorstTread()
    {
        var worst = float.NaN;
        for (var wheel = Wheel.LeftFront; wheel <= Wheel.RightRear; wheel++) worst = float.MinNumber(worst, race.Tyres.Tread(wheel).Value);
        return worst;
    }

    /// <summary>Counts every ordinary drive through every part of the lap.</summary>
    /// <param name="counts">The driver is on the track and nothing slows him down.</param>
    public void Follow(int me, Signs signs, float ahead, float behind, bool counts)
    {
        var part = counts ? Math.Min((int)(race.Frame.Cars[me].LapFraction * Parts), Parts - 1) : -1;
        if (_part >= 0 && part >= 0) _seconds[_part] += (float)Math.Clamp(race.Now - _at, 0, 1);
        _at = race.Now;
        if (part != _part)
        {
            var next = _part >= 0 && part == (_part + 1) % Parts;
            if (next && _whole)
            {
                _latest[_part] = _passing | Lasting(me);
                _passes[_part * Kinds]++;
                for (var kind = 1; kind < Kinds; kind++) _passes[(_part * Kinds) + kind] += (_latest[_part] >> kind) & 1;
                _driven |= part == 0;
            }
            (_part, _whole, _passing) = (part, next, 0);
        }
        if (part >= 0) _passing |= Passing(signs, ahead, behind);
    }

    // ---- places ----

    /// <summary>Strongest first. A place is found by looking for the closest crowd, taking it out, and looking again.</summary>
    public HotSpot[] Find(IReadOnlyList<IncidentRecord> today)
    {
        var left = _learned.Concat(today).Where(record => record.Fraction is >= 0 and < 1).Select(record => (At: TimeShare(record.Fraction), Record: record)).OrderBy(entry => entry.At).ToList();
        var (all, spots) = (left.Count, new List<HotSpot>());
        while (spots.Count < MostSpots)
        {
            var (first, count, chance) = Densest(left, all);
            if (count < 2) break;
            var crowd = Enumerable.Range(first, count).Select(i => left[i % left.Count].Record).ToList();
            spots.Add(Describe(crowd, chance));
            left.RemoveAll(entry => crowd.Contains(entry.Record));
        }
        var found = spots.OrderBy(spot => spot.ByChance).ToArray();
        _warnings = [.. found.Where(spot => spot.Proven).Select(spot => Array.Find(_warnings, old => Apart(old.Spot.Fraction, spot.Fraction) < 0.01f) is { } known ? known with { Spot = spot } : new Warning(spot))];
        return found;
    }

    /// <summary>
    /// The crowd that is hardest to explain by luck, and the chance that luck makes one like it somewhere on the lap. By luck an
    /// incident is as likely in one second of the lap as in any other, so all is counted in time, not in metres.
    /// </summary>
    private static (int First, int Count, float Chance) Densest(List<(float At, IncidentRecord Record)> events, int all)
    {
        var best = (First: 0, Count: 0, Chance: 1f);
        foreach (var width in Widths)
        {
            for (var first = 0; first < events.Count; first++)
            {
                var count = 1;
                while (count < events.Count && events[(first + count) % events.Count].At + (first + count >= events.Count ? 1 : 0) - events[first].At <= width) count++;
                if (count < 2) continue;
                var chance = ByLuck(count, all, width);
                if (chance < best.Chance || (chance == best.Chance && count > best.Count)) best = (first, count, chance);
            }
        }
        return best;
    }

    /// <summary>Chance that at least one window of this width holds so many of all incidents. Checked against random draws: exact for few, a little too careful for many.</summary>
    internal static float ByLuck(int count, int all, double width)
    {
        // At least count - 1 of the others follow one of them closely.
        var (fewer, term) = (0.0, Math.Pow(1 - width, all - 1));
        for (var others = 0; others < count - 1; others++)
        {
            fewer += term;
            term *= (all - 1 - others) / (others + 1.0) * width / (1 - width);
        }
        return (float)(1 - Math.Exp(-all * Math.Max(0, 1 - fewer)));
    }

    /// <summary>Where a place lies in the driver's lap when the lap is cut by time. By distance until a lap is known.</summary>
    private float TimeShare(float fraction)
    {
        var all = _seconds.Sum();
        if (Array.Exists(_seconds, static seconds => seconds == 0)) return fraction;
        var part = (int)(fraction * Parts);
        return (_seconds.AsSpan(0, part).ToArray().Sum() + (_seconds[part] * ((fraction * Parts) - part))) / all;
    }

    private HotSpot Describe(List<IncidentRecord> crowd, float chance)
    {
        var start = crowd[0].Fraction;
        var middle = start + crowd.Average(record => TrafficTrail.Way(start, record.Fraction));
        middle -= MathF.Floor(middle);
        var corner = race.Track.CornerAt(middle)?.Number ?? crowd.GroupBy(record => record.Corner).MaxBy(group => group.Count())!.Key;
        var spot = new HotSpot(middle, corner, crowd.Count, crowd.Sum(record => Math.Max(0, record.Points)), crowd.Select(record => record.Visit).Distinct().Count(), chance, Condition.None, float.NaN);
        // Drives in which something went wrong were not counted.
        var parts = crowd.Select(record => (int)(record.Fraction * Parts)).Distinct().ToArray();
        var others = parts.Sum(part => _passes[part * Kinds]);
        if (others < EnoughPasses) return spot;
        var surest = 0.95;
        for (var kind = 1; kind < Kinds; kind++)
        {
            var with = crowd.Count(record => ((record.Conditions >> kind) & 1) != 0);
            if (with < EnoughShared) continue;
            var usual = (parts.Sum(part => _passes[(part * Kinds) + kind]) + 0.5f) / (others + 1);
            var (sure, strength) = Compare(with, crowd.Count, usual);
            if (sure <= surest) continue;
            surest = sure;
            spot = spot with { Condition = (Condition)kind, Strength = (float)strength, With = with, Usual = usual, Strong = with >= 5 && sure >= 0.98 };
        }
        return spot;
    }

    /// <summary>
    /// How sure it is that things happen more often under a condition, and how many times more often. The driver is compared
    /// with himself: so many of his other passes had the condition too. It begins sceptical: without good evidence a condition
    /// changes nothing.
    /// </summary>
    internal static (double Sure, double Strength) Compare(int with, int all, double usual)
    {
        const double sceptical = 0.7, step = 0.05;
        var (sum, more, mean) = (0.0, 0.0, 0.0);
        for (var i = -80; i <= 80; i++)
        {
            var times = Math.Exp(i * step);
            var share = usual * times / ((usual * times) + 1 - usual);
            var weight = Math.Pow(share, with) * Math.Pow(1 - share, all - with) * Math.Exp(-(i * step) * (i * step) / (2 * sceptical * sceptical));
            (sum, mean) = (sum + weight, mean + (weight * i * step));
            more += i > 0 ? weight : i == 0 ? weight / 2 : 0;
        }
        return (more / sum, Math.Exp(mean / sum));
    }

    // ---- announcing ----

    /// <summary>A proven place comes within ten seconds and it is like the other times there. On two laps, then not again before the conditions have changed.</summary>
    public HotSpot? Approaching(int me, float ahead, float behind)
    {
        HotSpot? next = null;
        var soonest = float.MaxValue;
        foreach (var warning in _warnings)
        {
            var seconds = race.Curves.Seconds(me, race.Frame.Cars[me].LapFraction, warning.Spot.Fraction).Value;
            var near = seconds <= AheadOfTime;
            if (warning.Near && !near) warning.Laps++;
            warning.Near = near;
            if (IsLikeThen(me, warning.Spot, ahead, behind)) warning.LikeThenAt = race.Now;
            else if (race.Now - warning.LikeThenAt > 300) warning.Laps = 0;
            if (!near || warning.LikeThenAt != race.Now || warning.Laps >= WarnedLaps || seconds >= soonest) continue;
            (next, soonest) = (warning.Spot, seconds);
        }
        return next;
    }

    private bool IsLikeThen(int me, HotSpot spot, float ahead, float behind)
    {
        // The wind there is that of the last lap. Kerb and floor are what the driver does there himself.
        return spot.Condition switch
        {
            Condition.None or Condition.Kerb or Condition.FloorContact => true,
            Condition.HeadWind or Condition.TailWind or Condition.SideWind => Has(_latest[(int)(spot.Fraction * Parts)]),
            Condition.CloseTraffic => Has(Passing(Signs.None, ahead, behind)),
            _ => Has(Lasting(me)),
        };

        bool Has(int conditions) => (conditions & Bit(true, spot.Condition)) != 0;
    }

    private static float Apart(float one, float other) => MathF.Abs(TrafficTrail.Way(one, other));

    /// <summary>A proven place and how often it was announced.</summary>
    private sealed record Warning(HotSpot Spot)
    {
        public int Laps;
        public bool Near;
        public double LikeThenAt = double.NegativeInfinity;
    }
}
