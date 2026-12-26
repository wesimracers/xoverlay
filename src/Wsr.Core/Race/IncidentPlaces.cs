using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What happened to the driver on one track in one class, and the drives that belong to it: only with them "often" means anything.</summary>
/// <param name="Visits">Sessions this rests on.</param>
/// <param name="Seconds">Time spent in each part of the lap.</param>
/// <param name="Passes">For each part: how often he drove through it, then how often under each <see cref="Condition"/>.</param>
/// <param name="Event">The newest of these sessions, see <see cref="RaceInfo.EventKey"/>.</param>
internal sealed record IncidentDocument(IncidentRecord[] Records, int Visits, float[] Seconds, int[] Passes, string Event) : KnowledgeDocument;

/// <summary>The driver's last races, on any track: whether something went wrong for him in the first lap, newest last.</summary>
/// <param name="Event">The newest of them.</param>
internal sealed record FirstLapsDocument(bool[] Trouble, string Event) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(IncidentDocument))]
[JsonSerializable(typeof(FirstLapsDocument))]
internal sealed partial class IncidentJson : JsonSerializerContext;

/// <summary>
/// Finds places where things keep happening to the driver, over all sessions, and what these moments have in common compared
/// with all his other passes there. Few cases prove little: every place carries the chance that it is only luck.
/// </summary>
internal sealed class IncidentPlaces(RaceState race, IncidentTape tape)
{
    private const int Parts = 50, Kinds = (int)Condition.FloorContact + 1, MostRecords = 200, MostSpots = 5, MostRaces = 10;
    /// <summary>Other passes through a place without which nothing can be compared, and incidents that must share a condition.</summary>
    private const int EnoughPasses = 20, EnoughShared = 3;
    /// <summary>Laps on which a place is announced: in the first ones he fights and hears nothing of it, and who has come past it so often without trouble needs no warning.</summary>
    private const int WarnedLaps = 5;
    /// <summary>Seconds. What the driver did so long before still belongs to a moment: the same for incidents and for ordinary passes, or a kerb that he always uses would look guilty.</summary>
    public const double JustBefore = 2;
    /// <summary>Widths of a place as a share of the lap time.</summary>
    private static readonly float[] Widths = [0.005f, 0.01f, 0.02f];

    /// <summary>Time spent in each part of the lap, and the share of the lap time that is over where it begins.</summary>
    private readonly float[] _seconds = new float[Parts], _over = new float[Parts + 1];
    private readonly int[] _passes = new int[Parts * Kinds], _latest = new int[Parts];
    private KnowledgeKey? _key;
    private IncidentRecord[] _learned = [];
    private bool[] _firstLaps = [];
    private int _visits, _part;
    private bool _whole, _driven, _goesOn;
    private double _at, _since;
    /// <summary>Share of a full tank after the last filling, and the least since then.</summary>
    private float _filled, _least;
    private Warning[] _warnings = [];

    /// <summary>The number of this session, counted for this track and class.</summary>
    public int Visit => _visits + 1;
    /// <summary>See <see cref="IncidentBook.FirstLaps"/>.</summary>
    public (int Trouble, int Races) FirstLaps => (_firstLaps.AsSpan().Count(true), _firstLaps.Length);

    public void Clear()
    {
        (_key, _learned, _firstLaps, _visits, _part, _whole, _driven, _goesOn, _warnings) = (null, [], [], 0, -1, false, false, false, []);
        (_filled, _least) = (float.NaN, float.NaN);
        Array.Clear(_seconds);
        Array.Clear(_passes);
        Array.Clear(_latest);
    }

    /// <summary>True when something was learned earlier.</summary>
    public bool Open(int me)
    {
        if (_key is not null || race.Info.Track.Key.Length == 0 || race.Info.Driver(me) is not { } driver) return false;
        _key = new KnowledgeKey("incidents", race.Info.Sim, race.Info.Track.Key, driver.ClassName.Length > 0 ? driver.ClassName : driver.CarPath);
        if (race.Knowledge.Load(FirstLapsKey, IncidentJson.Default.FirstLapsDocument) is { } races) _firstLaps = races.Event == race.Info.EventKey && races.Event.Length > 0 ? races.Trouble[..^1] : races.Trouble;
        if (race.Knowledge.Load(_key.Value, IncidentJson.Default.IncidentDocument) is not { } document) return false;
        // The app may have been started again in the middle of a race. Without a name nobody knows whether it is still the same session.
        _goesOn = document.Event == race.Info.EventKey;
        (_learned, _visits) = (document.Records, document.Visits - (_goesOn && document.Event.Length > 0 ? 1 : 0));
        if (document.Seconds.Length == _seconds.Length) document.Seconds.CopyTo(_seconds, 0);
        if (document.Passes.Length == _passes.Length) document.Passes.CopyTo(_passes, 0);
        return _learned.Length > 0;
    }

    private KnowledgeKey FirstLapsKey => new("first-laps", race.Info.Sim);

    public void Store(IReadOnlyList<IncidentRecord> today)
    {
        StoreFirstLap(today);
        if (_key is not { } key || (!_driven && today.Count == 0)) return;
        race.Knowledge.Save(key, new IncidentDocument([.. All(today).TakeLast(MostRecords)], Visit, [.. _seconds.Select(static seconds => MathF.Round(seconds, 1))], [.. _passes], race.Info.EventKey) { GameBuild = race.Info.GameBuild }, IncidentJson.Default.IncidentDocument);
    }

    private void StoreFirstLap(IReadOnlyList<IncidentRecord> today)
    {
        if (_key is null || race.Me < 0 || race.Session is not { IsRace: true, SawStart: true }) return;
        // A trip over the grass is none: what costs places there is a spin or a contact.
        var trouble = today.Any(static record => record is { Lap: <= 1, CloseCall: false, Points: not (0 or 1), Cause: not IncidentCause.OffTrack });
        if (trouble || race.Laps[race.Me].All.Length > 0) race.Knowledge.Save(FirstLapsKey, new FirstLapsDocument([.. _firstLaps.TakeLast(MostRaces - 1), trouble], race.Info.EventKey), IncidentJson.Default.FirstLapsDocument);
    }

    /// <summary>Everything that is known, oldest first. A race taken up again from its recording has its first part in the store already.</summary>
    private IEnumerable<IncidentRecord> All(IReadOnlyList<IncidentRecord> today) =>
        _learned.Where(old => !_goesOn || !today.Any(record => record.Lap == old.Lap && LapPlace.Apart(record.Fraction, old.Fraction) < 0.001f && Math.Abs(record.SessionTime - old.SessionTime) < 1)).Concat(today);

    // ---- under which conditions ----

    /// <summary>What is special now, one bit for each <see cref="Condition"/>.</summary>
    /// <param name="signs">What was seen at that moment and just before.</param>
    public int ConditionsNow(int me, Signs signs) => Lasting(me) | Passing(signs);

    /// <summary>What stays the same for a lap.</summary>
    private int Lasting(int me)
    {
        var (weather, tread, laps) = (race.Frame.Weather, WorstTread(), TyreLaps(me));
        return Bit(weather.Wetness >= 4, Condition.Wet) | Bit(weather.Wetness is 2 or 3, Condition.Damp) | Bit(weather.TrackTemp < 18, Condition.ColdTrack) | Bit(weather.TrackTemp > 40, Condition.HotTrack)
            | Bit(float.IsNaN(tread) ? laps >= 15 : tread < 0.6f, Condition.WornTyres) | Bit(laps == 0, Condition.ColdTyres) | Bit(_least > 0.7f, Condition.HeavyFuel) | Bit(_least < 0.3f * _filled, Condition.LateInStint);
    }

    private static int Passing(Signs signs) =>
        Bit((signs & Signs.HeadWind) != 0, Condition.HeadWind) | Bit((signs & Signs.TailWind) != 0, Condition.TailWind) | Bit((signs & Signs.SideWind) != 0, Condition.SideWind)
        | Bit((signs & (Signs.Close | Signs.Beside)) != 0, Condition.CloseTraffic) | Bit((signs & Signs.Kerb) != 0, Condition.Kerb) | Bit((signs & Signs.Floor) != 0, Condition.FloorContact);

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
    public void Follow(int me, bool counts)
    {
        var fuel = race.Frame.Player.FuelFraction;
        if (float.IsNaN(_filled) || fuel > _least + 0.02f) (_filled, _least) = (fuel, fuel);
        else _least = float.MinNumber(_least, fuel);
        var part = counts ? Math.Min((int)(race.Frame.Cars[me].LapFraction * Parts), Parts - 1) : -1;
        if (_part >= 0 && part >= 0) _seconds[_part] += (float)Math.Clamp(race.Now - _at, 0, 1);
        _at = race.Now;
        if (part == _part) return;
        var next = _part >= 0 && part == (_part + 1) % Parts;
        if (next && _whole)
        {
            _latest[_part] = ConditionsNow(me, tape.Seen(_since - JustBefore, race.Now));
            _passes[_part * Kinds]++;
            for (var kind = 1; kind < Kinds; kind++) _passes[(_part * Kinds) + kind] += (_latest[_part] >> kind) & 1;
            _driven |= part == 0;
        }
        (_part, _whole, _since) = (part, next, race.Now);
    }

    // ---- places ----

    /// <summary>Strongest first. A place is found by looking for the closest crowd, taking it out, and looking again.</summary>
    public HotSpot[] Find(IReadOnlyList<IncidentRecord> today)
    {
        // Until the driver has been everywhere every part counts the same.
        var isKnown = !Array.Exists(_seconds, static seconds => seconds == 0);
        for (var part = 0; part < Parts; part++) _over[part + 1] = _over[part] + (isKnown ? _seconds[part] : 1);
        for (var part = 1; part <= Parts; part++) _over[part] /= _over[Parts];
        var left = All(today).Where(record => record.Fraction is >= 0 and < 1).Select(record => (At: TimeShare(record.Fraction), Record: record)).OrderBy(entry => entry.At).ToArray();
        var (all, spots) = (left.Length, new List<HotSpot>());
        while (spots.Count < MostSpots)
        {
            var (first, count, chance) = Densest(left, all);
            if (count < 2) break;
            spots.Add(Describe([.. Enumerable.Range(first, count).Select(i => left[i % left.Length].Record)], chance));
            left = [.. left.Where((_, i) => (i - first + left.Length) % left.Length >= count)];
        }
        var found = spots.OrderBy(spot => spot.ByChance).ToArray();
        _warnings = [.. found.Where(spot => spot.Proven || spot.Again).Select(spot => Array.Find(_warnings, old => LapPlace.Apart(old.Spot.Fraction, spot.Fraction) < 0.01f) is { } known && (known.Spot.Again || !spot.Again) ? known with { Spot = spot } : new Warning(spot))];
        return found;
    }

    /// <summary>
    /// The crowd that is hardest to explain by luck, and the chance that luck makes one like it somewhere on the lap. By luck an
    /// incident is as likely in one second of the lap as in any other, so all is counted in time, not in metres.
    /// </summary>
    private static (int First, int Count, float Chance) Densest(ReadOnlySpan<(float At, IncidentRecord Record)> events, int all)
    {
        var best = (First: 0, Count: 0, Chance: 1f);
        foreach (var width in Widths)
        {
            var (first, most, until) = (0, 1, 0);
            for (var from = 0; from < events.Length; from++)
            {
                while (until < from + events.Length && events[until % events.Length].At + (until / events.Length) - events[from].At <= width) until++;
                if (until - from > most) (first, most) = (from, until - from);
            }
            if (most < 2) continue;
            var chance = ByLuck(most, all, width);
            if (chance < best.Chance || (chance == best.Chance && most > best.Count)) best = (first, most, chance);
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

    /// <summary>Where a place lies in the driver's lap when the lap is cut by time.</summary>
    private float TimeShare(float fraction)
    {
        var part = (int)(fraction * Parts);
        return _over[part] + ((_over[part + 1] - _over[part]) * ((fraction * Parts) - part));
    }

    private HotSpot Describe(List<IncidentRecord> crowd, float chance)
    {
        var start = crowd[0].Fraction;
        var middle = LapPlace.Within(start + crowd.Average(record => LapPlace.Way(start, record.Fraction)));
        var spot = new HotSpot(middle, crowd.Count, crowd.Sum(record => Math.Max(0, record.Points)), crowd.Select(record => record.Visit).Distinct().Count(), chance, Condition.None) { Today = crowd.Count(record => record.Visit == Visit && !record.CloseCall) };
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
            if (with <= usual * crowd.Count) continue;
            var sure = SureOf(with, crowd.Count, usual);
            if (!(sure > surest)) continue;
            surest = sure;
            spot = spot with { Condition = (Condition)kind, With = with, Usual = usual, Strong = with >= 5 && sure >= 0.98 };
        }
        return spot;
    }

    /// <summary>
    /// How sure it is that things happen more often under a condition. The driver is compared with himself: so many of his other
    /// passes had the condition too. It begins sceptical: without good evidence a condition changes nothing.
    /// </summary>
    internal static double SureOf(int with, int all, double usual)
    {
        const double sceptical = 0.7, step = 0.1;
        var (sum, more) = (0.0, 0.0);
        for (var i = -30; i <= 30; i++)
        {
            var times = Math.Exp(i * step);
            var share = usual * times / ((usual * times) + 1 - usual);
            var weight = Math.Pow(share, with) * Math.Pow(1 - share, all - with) * Math.Exp(-(i * step) * (i * step) / (2 * sceptical * sceptical));
            sum += weight;
            more += i > 0 ? weight : i == 0 ? weight / 2 : 0;
        }
        return more / sum;
    }

    // ---- announcing ----

    /// <summary>Such a place comes soon and it is like the other times there. On some laps, then not again before the conditions have changed or it has happened there again and again today.</summary>
    public HotSpot? Approaching(int me)
    {
        HotSpot? next = null;
        var soonest = float.MaxValue;
        foreach (var warning in _warnings)
        {
            var seconds = race.Curves.Seconds(me, race.Frame.Cars[me].LapFraction, warning.Spot.Fraction).Value;
            var near = seconds <= IncidentBook.InTime;
            if (warning.Near && !near) warning.Laps++;
            warning.Near = near;
            if (IsLikeThen(me, warning.Spot)) warning.LikeThenAt = race.Now;
            else if (race.Now - warning.LikeThenAt > 300) warning.Laps = 0;
            if (!near || warning.LikeThenAt != race.Now || warning.Laps >= WarnedLaps || seconds >= soonest) continue;
            (next, soonest) = (warning.Spot, seconds);
        }
        return next;
    }

    private bool IsLikeThen(int me, HotSpot spot)
    {
        // The wind there is that of the last lap. Kerb and floor are what the driver does there himself.
        return spot.Condition switch
        {
            Condition.None or Condition.Kerb or Condition.FloorContact => true,
            Condition.HeadWind or Condition.TailWind or Condition.SideWind => Has(_latest[(int)(spot.Fraction * Parts)]),
            Condition.CloseTraffic => Has(Passing(tape.At(race.Now).Signs)),
            _ => Has(Lasting(me)),
        };

        bool Has(int conditions) => (conditions & Bit(true, spot.Condition)) != 0;
    }

    /// <summary>A place and how often it was announced.</summary>
    private sealed record Warning(HotSpot Spot)
    {
        public int Laps;
        public bool Near;
        public double LikeThenAt = double.NegativeInfinity;
    }
}
