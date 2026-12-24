using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>Where cars of one class left the track here, oldest first. Cars have only a number, so that nobody can be found again.</summary>
internal sealed record TrapDocument(float[] DryPlaces, int[] DryCars, float[] WetPlaces, int[] WetCars, int Sessions) : KnowledgeDocument;

/// <summary>The normal dry lap of a class here in <see cref="FieldScout.Parts"/>: the best lap of the middle one of so many cars.</summary>
internal sealed record DryLapDocument(float[] Seconds, int Cars) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(TrapDocument))]
[JsonSerializable(typeof(DryLapDocument))]
internal sealed partial class ScoutJson : JsonSerializerContext;

/// <summary>What the scout keeps for next time, for every class in the field: the places that catch people and the normal dry lap.</summary>
public sealed partial class FieldScout
{
    /// <summary>iRacing counts a car as off the track only when all four tyres are, since this version. Older places do not compare.</summary>
    private const string OffTrackRule = "2026.12.16";
    /// <summary>Seconds in which leaving the track again is still the same moment.</summary>
    private const double OneMoment = 8;
    /// <summary>A trap reaches this share of the lap to either side.</summary>
    private const float Near = 0.01f;
    private const int MostTraps = 3, MostMoments = 400, MomentsOfOneCar = 3;
    /// <summary>In every session each car gets a number of its own. The last one is that of the driver himself.</summary>
    private const int Numbers = Frame.MaxCars + 1;

    private readonly Dictionary<int, Group> _groups = [];
    private readonly TrapPlace[] _traps = new TrapPlace[MostTraps];
    private int _trapCount;
    private (Group? Group, bool Wet, int Moments) _trapsOf;

    /// <summary>At most three, the worst first. Learned over sessions, for the player's class and for wet or dry as it is now.</summary>
    public ReadOnlySpan<TrapPlace> Traps => _traps.AsSpan(0, _trapCount);

    /// <summary>From "very lightly wet" on. Cars slide at other places then, and passing costs something else.</summary>
    internal bool IsWet => Frame.Weather.Wetness >= 3;

    public override void Store()
    {
        if (Info.Track.Key.Length == 0) return;
        foreach (var group in _groups.Values)
        {
            if (group.Dry.Count + group.Wet.Count > group.Learned)
            {
                var (dry, wet) = (group.Dry.TakeLast(MostMoments).ToArray(), group.Wet.TakeLast(MostMoments).ToArray());
                var traps = new TrapDocument(PlacesOf(dry), CarsOf(dry), PlacesOf(wet), CarsOf(wet), group.Session + 1) { GameBuild = Info.GameBuild };
                Race.Knowledge.Save(KeyOf("traps", group.Name), traps, ScoutJson.Default.TrapDocument);
            }
            if (group.DryLapCars < Math.Max(1, group.LearnedLapCars)) continue;
            var lap = new DryLapDocument([.. group.DryLap!], group.DryLapCars) { GameBuild = Info.GameBuild };
            Race.Knowledge.Save(KeyOf("dry-lap", group.Name), lap, ScoutJson.Default.DryLapDocument);
        }

        static float[] PlacesOf(Moment[] moments) => [.. moments.Select(moment => moment.Place)];
        static int[] CarsOf(Moment[] moments) => [.. moments.Select(moment => moment.Car)];
    }

    private KnowledgeKey KeyOf(string topic, string group) => new(topic, Info.Sim, Info.Track.Key, group);

    private void ResetTraps()
    {
        _groups.Clear();
        (_trapCount, _trapsOf) = (0, default);
    }

    private Group GroupOf(DriverEntry driver)
    {
        if (_groups.TryGetValue(driver.ClassId, out var known)) return known;
        var group = _groups[driver.ClassId] = new Group(NameOf(driver));
        if (Info.Track.Key.Length == 0) return group;
        if (Race.Knowledge.Load(KeyOf("traps", group.Name), ScoutJson.Default.TrapDocument) is { } traps && Holds(traps) && !IsOldRule(traps)) group.Take(traps);
        if (Race.Knowledge.Load(KeyOf("dry-lap", group.Name), ScoutJson.Default.DryLapDocument) is { Seconds.Length: Parts } lap && Holds(lap))
            (group.DryLap, group.LearnedLapCars) = ([.. lap.Seconds], lap.Cars);
        return group;
    }

    /// <summary>The name under which a class is kept: its number means something else in the next session.</summary>
    internal static string NameOf(DriverEntry driver) => driver.ClassName.Length > 0 ? driver.ClassName : driver.CarPath;

    private bool Holds(KnowledgeDocument document) => !GameUpdate.Between(Info.Sim, document.GameBuild, Info.GameBuild);

    private bool IsOldRule(TrapDocument traps) => Info.Sim == Sim.IRacing && string.CompareOrdinal(traps.GameBuild, OffTrackRule) < 0;

    /// <summary>A car has left the track.</summary>
    private void NoteOff(int car, DriverEntry driver, float place)
    {
        var group = GroupOf(driver);
        var moments = IsWet ? group.Wet : group.Dry;
        // As it is stored: exact to a metre.
        place = MathF.Round(place, 4) % 1;
        var who = car == Race.Me ? Frame.MaxCars : car;
        group.Recognise(moments, place, who);
        var number = (group.Session * Numbers) + who;
        var before = 0;
        foreach (var moment in moments)
            if (IsSame(moment.Car, number) && Apart(moment.Place, place) <= Near) before++;
        // Who cuts the same corner on every lap says something about himself, not about the place.
        if (before < MomentsOfOneCar) moments.Add(new Moment(place, number));
    }

    /// <summary>In another session everybody else counts as somebody else, but the driver stays who he is: he alone never makes a trap.</summary>
    private static bool IsSame(int one, int other) => one == other || (one % Numbers == Frame.MaxCars && other % Numbers == Frame.MaxCars);

    private static float Apart(float one, float other) => MathF.Abs(one - other - MathF.Round(one - other));

    /// <summary>
    /// A trap is a place where at least three different cars left the track at least four times, and four times as often as on
    /// the average of the lap. Looked for again only when something has changed.
    /// </summary>
    private void FindTraps()
    {
        var group = Info.Driver(Race.Me) is { } me ? GroupOf(me) : null;
        var moments = IsWet ? group?.Wet : group?.Dry;
        var now = (group, IsWet, moments?.Count ?? 0);
        if (now == _trapsOf) return;
        (_trapsOf, _trapCount) = (now, 0);
        if (moments is null) return;
        Span<Moment> places = stackalloc Moment[MostMoments * 2];
        var count = 0;
        for (var i = Math.Max(0, moments.Count - MostMoments); i < moments.Count; i++)
        {
            places[count++] = moments[i];
            // Once more behind the line, for a window that lies across it.
            if (moments[i].Place < 2 * Near) places[count++] = moments[i] with { Place = moments[i].Place + 1 };
        }
        places = places[..count];
        places.Sort();
        var enough = Math.Max(4, 4 * 2 * Near * Math.Min(moments.Count, MostMoments));
        while (_trapCount < MostTraps && Fullest(places) is var (first, length) && length >= enough)
        {
            var trap = places.Slice(first, length);
            var (sum, cars) = (0f, 0);
            for (var i = 0; i < trap.Length; i++)
            {
                sum += trap[i].Place;
                var seen = false;
                foreach (var earlier in trap[..i]) seen |= IsSame(earlier.Car, trap[i].Car);
                if (!seen) cars++;
            }
            var middle = sum / trap.Length;
            if (cars >= 3) _traps[_trapCount++] = new TrapPlace(middle - MathF.Floor(middle), length, cars, IsWet);
            var left = 0;
            foreach (var moment in places)
                if (Apart(moment.Place, middle) > 2 * Near) places[left++] = moment;
            places = places[..left];
        }
    }

    /// <summary>The stretch of 2% of the lap with the most moments.</summary>
    private static (int First, int Length) Fullest(ReadOnlySpan<Moment> places)
    {
        var best = (First: 0, Length: 0);
        for (int first = 0, end = 0; first < places.Length; first++)
        {
            while (end < places.Length && places[end].Place - places[first].Place <= 2 * Near) end++;
            if (end - first > best.Length) best = (first, end - first);
        }
        return best;
    }

    /// <summary>A car has driven its best dry lap. As soon as three cars of a class have one, the middle one shows what is normal.</summary>
    private void TakeDryLap(DriverEntry driver)
    {
        Span<(float Lap, int Car)> laps = stackalloc (float, int)[Frame.MaxCars];
        var count = 0;
        for (var car = 0; car < Frame.CarCount; car++)
            if (_runners[car] is { HasBest: true } runner && Info.Driver(car)?.ClassId == driver.ClassId) laps[count++] = (runner.BestLap, car);
        if (count < 3) return;
        laps[..count].Sort();
        var group = GroupOf(driver);
        _runners[laps[count / 2].Car]!.Best.CopyTo(group.DryLap ??= new float[Parts], 0);
        group.DryLapCars = count;
    }

    /// <summary>A car left the track here. <paramref name="Car"/> is its number in the session plus <see cref="Numbers"/> for every session before.</summary>
    private readonly record struct Moment(float Place, int Car) : IComparable<Moment>
    {
        public int CompareTo(Moment other) => Place.CompareTo(other.Place);
    }

    /// <summary>What is known about one class on this track.</summary>
    private sealed class Group(string name)
    {
        public string Name { get; } = name;
        public List<Moment> Dry { get; } = [];
        public List<Moment> Wet { get; } = [];
        /// <summary>Sessions this rests on already, and moments from them.</summary>
        public int Session { get; private set; }
        public int Learned { get; private set; }
        private int NewestSession => (Session - 1) * Numbers;
        /// <summary>Of this session as soon as three cars have a clean dry lap, before that from an earlier one, else null.</summary>
        public float[]? DryLap;
        public int DryLapCars, LearnedLapCars;

        public void Take(TrapDocument document)
        {
            Session = document.Sessions;
            Fill(Dry, document.DryPlaces, document.DryCars);
            Fill(Wet, document.WetPlaces, document.WetCars);
            Learned = Dry.Count + Wet.Count;
        }

        /// <summary>
        /// When the app is started again in the middle of a session, it plays the session once more from the recording. That shows
        /// at the first car off the track: it is the same one at exactly the same place as the first one of the newest session we
        /// know. That session begins anew then, or it would count twice.
        /// </summary>
        public void Recognise(List<Moment> moments, float place, int who)
        {
            if (moments.Count == 0 || moments[^1].Car >= Session * Numbers) return;
            var first = moments.Find(moment => moment.Car >= NewestSession);
            if (first.Car != NewestSession + who || first.Place != place) return;
            foreach (var list in new[] { Dry, Wet }) list.RemoveAll(moment => moment.Car >= NewestSession);
            Session--;
            Learned = Dry.Count + Wet.Count;
        }

        private void Fill(List<Moment> moments, float[] places, int[] cars)
        {
            for (var i = 0; i < Math.Min(places.Length, cars.Length); i++)
                if (places[i] is >= 0 and < 1 && cars[i] >= 0 && cars[i] < Session * Numbers) moments.Add(new Moment(places[i], cars[i]));
        }
    }
}
