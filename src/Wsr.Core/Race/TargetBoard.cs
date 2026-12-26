using Wsr.Core.Knowledge;

namespace Wsr.Core.Race;

/// <summary>The one thing that explains most of the time between two passes of a corner.</summary>
public enum TargetCause : byte
{
    None, BrakesLater, BrakesLess, CarriesSpeed, ThrottleEarlier, OtherGear, SpeedOnTheStraight,
    /// <summary>The driver takes his foot off long before he brakes.</summary>
    LiftsLater,
}

/// <summary>
/// One corner: the driver's typical pass in this session against the target lap. Every difference says what the TARGET does:
/// seconds he is faster, metres he brakes later, m/s he is faster at the slowest point, metres his foot is down earlier.
/// NaN = could not be measured. A bend that both take flat out has none: its time belongs to the corner before.
/// </summary>
/// <param name="Lost">Seconds, positive = the target is faster here. All corners together are the difference of the two laps.</param>
/// <param name="Worth">Of that, what is more than the driver loses everywhere: a full tank and old tyres cost time in every corner, a mistake only in one.</param>
/// <param name="Passes">How many clean passes it rests on.</param>
public sealed record TargetCorner(Corner Corner, float Lost, float Worth, float BrakesLater, float SlowestFaster, float ThrottleEarlier, sbyte Gear, sbyte HisGear, TargetCause Cause, int Passes)
{
    /// <summary>The driver's lap with the pass that is typical here, in the same form as the target: for the graph of both. Null = not known.</summary>
    public TargetLap? Mine { get; init; }
    /// <summary>The piece of road that belongs to it, lap fractions: from just before the braking to just before the next one. It may go over the line.</summary>
    public float From { get; init; }
    public float Until { get; init; }
    /// <summary>It stands out from the other corners, by more than chance: worth a word without being asked.</summary>
    public bool Clear { get; init; }
    /// <summary>Metres that he keeps his foot down longer before he brakes, NaN where one of them does not brake; and seconds that he rolls less with both feet up.</summary>
    public float LiftsLater { get; init; } = float.NaN;
    public float RollsLess { get; init; }
}

/// <summary>What the newest lap has lost in one corner against the quickest pass that is known: the target's, that of his best lap, or of another one of his last laps.</summary>
/// <param name="Corner">His last passes, at most three with the newest one, against that pass: how he takes the corner lately.</param>
/// <param name="Now">Seconds that the newest pass alone has lost, on top of what was lost everywhere on this lap.</param>
/// <param name="Against">The lap with the quickest pass; <paramref name="Newest"/> is the one that has just ended.</param>
/// <param name="Spoiled">He was off the road there. What it has cost is true, but not how he takes the corner.</param>
public sealed record TargetLoss(TargetCorner Corner, float Now, TargetLap Against, TargetLap Newest, bool Spoiled)
{
    /// <summary>It has gone wrong on this lap, and does not usually: true for the lap, but nothing to teach him.</summary>
    public bool IsSlip => Spoiled || Corner.Worth < Now / 2;
}

/// <param name="Lap">See <see cref="LapRecord.Number"/>.</param>
/// <param name="Corners">In driving order. Empty as long as there is no other lap on a road like this one.</param>
public sealed record TargetLosses(int Lap, IReadOnlyList<TargetLoss> Corners)
{
    public static readonly TargetLosses None = new(-1, []);
}

public enum CueKind : byte { None, Brake, Throttle }

/// <summary>The next moment a sound belongs to.</summary>
/// <param name="At">See <see cref="RaceState.Now"/>. Worked out anew for every frame from where the driver is and how fast.</param>
/// <param name="Corner">Our own count, see <see cref="Race.Corner.Number"/>.</param>
public readonly record struct TargetCue(CueKind Kind, double At, int Corner)
{
    public static readonly TargetCue None = new(CueKind.None, double.PositiveInfinity, 0);

    /// <summary>Not only the same moment, seen anew from the next frame: another place, or the same one a lap later.</summary>
    public bool IsAnother(in TargetCue before) => Kind != before.Kind || Corner != before.Corner || At > before.At + 1;
}

/// <summary>
/// The driver against one other lap: a lap file, or his own best. Where he is now, corner by corner, and what comes next.
/// Everything is compared at the same place of the road. Wet roads and laps in traffic are left out.
/// </summary>
public sealed class TargetBoard(RaceState race) : RaceModule(race)
{
    /// <summary>What kind of lap says nothing about how he takes a corner. A slow one is only looked at for what went wrong in it.</summary>
    private const LapMarks Unfit = LapMarks.In | LapMarks.Out | LapMarks.Neutralised | LapMarks.First | LapMarks.Incomplete;
    private const int MostDrives = 12;
    /// <summary>Seconds: a longer slide spoils a corner.</summary>
    private const float LongSlide = 0.5f;
    private readonly List<TargetDrive> _drives = [];
    private readonly TargetCues _cues = new();
    /// <summary>Where the driver was at every sample of <see cref="PedalTrace"/>.</summary>
    private readonly float[] _places = new float[PedalTrace.Length];
    // private TargetLap? _chosen;  // 261226-134130 CLA
    private TargetLap? _chosen, _best, _file, _session, _optimum;  // 261226-174142 CLA
    /// <summary>For every sector the lap in which he was the quickest there, in this session.</summary>
    private TargetLap[] _sectors = [];
    private float _place = float.NaN;
    private double _placeAt;
    private TargetComparison _found = TargetComparison.None;
    private KnowledgeKey? _key;
    private long _taken, _seen;
    private int _version = -1;
    /// <summary>The own best lap is not stored yet; it is from another season of the game.</summary>
    private bool _newOwn, _ownIsOld;

    /// <summary>The lap he drives against. Null = none chosen, none that fits, or it means nothing now (a dry lap on a wet road).</summary>
    public TargetLap? Lap => Race.Track.IsWet ? null : _chosen;

    /// <summary>There is a target, but it was driven in the dry and the road is wet.</summary>
    public bool IsTooWet => Race.Track.IsWet && _chosen is not null;

    /// <summary>His own best clean lap on a dry road here in this car, from today or an earlier evening. Null until he has driven one.</summary>
    public TargetLap? Own { get; private set; }

    /// <summary>His fastest clean lap on a dry road in this session.</summary>
    public TargetLap? SessionBest => Race.Track.IsWet ? null : _session;

    /// <summary>His best sectors of this session in one lap. One that nobody has driven in one piece, unless all of them come from the same lap: then it is that one.</summary>
    public TargetLap? Optimum => Race.Track.IsWet ? null : _optimum;

    /// <summary>
    /// For whoever shows a lap that he has named himself, and not the one that is driven against: his own best one, also when only the game knows it, and the lap file for this car and track, the chosen one or
    /// the fastest. Null when there is none, on a wet road, and until <see cref="Ask"/> was called: nobody reads files for nothing.
    /// </summary>
    public (TargetLap? Best, TargetLap? File) ByName => Race.Track.IsWet ? default : (_best ?? Own, _file);

    /// <summary>Somebody shows <see cref="ByName"/>.</summary>
    public bool IsAsked { get; private set; }

    public void Ask() => IsAsked = true;

    /// <summary>On the race thread, by whoever keeps the laps.</summary>
    public void Name(TargetLap? best, TargetLap? file) => (_best, _file) = (best, file);

    /// <summary>What was found speaks of a dry road. As long as it is wet nobody gets it.</summary>
    private TargetComparison Found => Race.Track.IsWet ? TargetComparison.None : _found;

    /// <summary>In driving order. Empty until there are three clean passes to compare, and while the road is wet. After a stop it stays as it was until there are enough laps with this tank.</summary>
    public IReadOnlyList<TargetCorner> Corners => Found.Corners;

    /// <summary>Laps without a mistake that are still missing until there is something to compare.</summary>
    public int LapsMissing => _found.Corners.Count > 0 ? 0 : Math.Max(1, TargetReview.FewestPasses - _drives.Count(static drive => !IsWet(drive.Record)));

    private static bool IsWet(in LapRecord lap) => TrackModel.Wet(lap.Wetness, lap.Tyre);

    /// <summary>The corners worth working on, at most three, the most expensive first.</summary>
    public IReadOnlyList<TargetCorner> Worst => Found.Worst;

    /// <summary>Share of the lap time that he loses in all corners alike: tank, tyres, car, the day. The rest of <see cref="TargetCorner.Lost"/> is in <see cref="TargetCorner.Worth"/>.</summary>
    public float Everywhere => Found.Everywhere;

    /// <summary>
    /// The newest lap that can be compared, each corner of it against the quickest pass that is known. In place of <see cref="Corners"/> it needs no target, one other lap is
    /// enough, and it is there on a wet road too: then only against laps in the wet.
    /// </summary>
    public TargetLosses Newest { get; private set; } = TargetLosses.None;

    /// <summary>The next braking or throttle point worth a sound, however far away. It stays until its moment is over. None when no cue comes at all.</summary>
    public TargetCue Next { get; private set; } = TargetCue.None;

    /// <summary>On the race thread, by whoever keeps the laps.</summary>
    public void Choose(TargetLap? lap)
    {
        if (ReferenceEquals(lap, _chosen)) return;
        (_chosen, _found) = (lap, TargetComparison.None);
        _cues.Reset();
        Compare();
    }

    // public (byte Throttle, byte Brake, sbyte Turn) Then(int back)  // 261226-134130 CLA
    // removed  261226-134130 CLA
    // {  // 261226-140050 CLA
    // removed  261226-134130 CLA
        // if (Lap is not { } lap || back < 0 || back >= Math.Min(_taken, PedalTrace.Length)) return default;  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var place = _places[(int)((_taken - 1 - back) % PedalTrace.Length)];  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // if (float.IsNaN(place)) return default;  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var (throttle, brake, _) = lap.PedalsAt(place);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // return (throttle, brake, lap.TurnAt(place));  // 261226-134130 CLA
        // removed  261226-134130 CLA
    // }  // 261226-140050 CLA
    // removed  261226-134130 CLA
    /// <summary>
    /// Where he was at this sample of <see cref="PedalTrace.At"/>, as a lap fraction. What another lap did there lies right under his own lines when both do the same. NaN in the pits, out of the car, and older than
    /// known.
    /// </summary>
    public float PlaceThen(long back) => back >= 0 && back < Math.Min(_taken, PedalTrace.Length) ? _places[(_taken - 1 - back) & (PedalTrace.Length - 1)] : float.NaN;

    public override void Reset()
    {
        _drives.Clear();
        _cues.Reset();
        // (_chosen, _found, Newest, Own, _key, Next) = (null, TargetComparison.None, TargetLosses.None, null, null, TargetCue.None);  // 261226-134130 CLA
        (_chosen, _best, _file, _place, _found, Newest, Own, _key, Next) = (null, null, null, float.NaN, TargetComparison.None, TargetLosses.None, null, null, TargetCue.None);  // 261226-134130 CLA
        (_taken, _seen, _version, _newOwn, _ownIsOld) = (0, Race.Events.LastNumber, -1, false, false);
        (_session, _optimum, _sectors) = (null, null, []);
    }

    public override void Update()
    {
        if (_key is null) Recall();
        // var place = Race.Me >= 0 && !Frame.PlayerCar.OnPitRoad ? Race.Track.Here : float.NaN;  // 261226-134130 CLA
        NotePlaces(Race.Me >= 0 && !Frame.PlayerCar.OnPitRoad ? Race.Track.Here : float.NaN);  // 261226-134130 CLA
        // for (; _taken < Race.Pedals.Taken; _taken++) _places[(int)(_taken % PedalTrace.Length)] = place;  // 261226-134130 CLA
        // removed  261226-134130 CLA
        while (Race.Events.TryNext(ref _seen, out var happened))
            if (happened.Kind == RaceEventKind.LapCompleted && happened.Car == Race.Me && Race.Laps[Race.Me].All is [.., var lap]) TakeLap(lap);
        if (_version != Race.Track.Version)
        {
            // Other corners: what was found before has their old numbers.
            (_version, _found, Newest) = (Race.Track.Version, TargetComparison.None, TargetLosses.None);
            _cues.Reset();
            Compare();
        }
        Next = Lap is { } target ? _cues.Next(Race, target) : TargetCue.None;
    }

    /// <summary>One for every new sample, between where he was with the picture before and where he is now.</summary>
    private void NotePlaces(float place)
    {
        var (fresh, way) = (Race.Pedals.Taken - _taken, LapPlace.Way(_place, place));
        // A sample lies up to a step before this picture: with two pictures for each of them it is not worth more than this.
        for (var i = fresh; i > 0; i--, _taken++)
        {
            var share = Race.Now > _placeAt ? (float)Math.Clamp((Race.Pedals.NextAt - ((double)i / PedalTrace.PerSecond) - _placeAt) / (Race.Now - _placeAt), 0, 1) : 1;
            _places[_taken & (PedalTrace.Length - 1)] = float.IsNaN(way) ? place : LapPlace.Within(_place + (way * share));
        }
        (_place, _placeAt) = (place, Race.Now);
    }

    // ---- a lap is over ----

    private void TakeLap(LapRecord lap)
    {
        if ((lap.Marks & Unfit) != 0 || !(lap.Time > 0) || !Race.Track.TryLap(lap, out var from, out var until)) return;
        var samples = Race.Track.Trace.Borrow(from, until);
        if (samples.Count < 2) return;
        var slides = Race.Driving.Slides.Where(slide => slide.Lap == lap.Number && slide.Seconds > LongSlide).ToArray();
        var (length, build, corners, cuts, version) = (Race.Track.Length, GameUpdate.DayOf(Info.GameBuild), Race.Track.Corners, Race.Track.Cuts(), Race.Track.Version);
        Race.InBackground(() =>
        {
            var driven = TargetLap.From(samples, length, lap.Time, build, out var marks);
            TrackTrace.GiveBack(samples);
            if (driven is null) return null;
            foreach (var slide in slides)
                for (var step = (int)(slide.Fraction * driven.Steps); step <= driven.Steps && driven.Seconds[step] < driven.SecondsAt(slide.Fraction) + slide.Seconds; step++) marks[step] |= TraceMarks.OffTrack;
            return new TargetDrive(driven, lap, marks, TargetReview.PassesOf(driven, marks, corners, cuts), version);
        }, Take);
    }

    private void Take(TargetDrive? drive)
    {
        if (drive is null) return;
        if (drive.Record.IsClean && !IsWet(drive.Record) && (_ownIsOld || !(drive.Lap.Time >= Own?.Time))) (Own, _newOwn, _ownIsOld) = (drive.Lap, true, false);
        if (drive.Record.IsClean && !IsWet(drive.Record)) TakeSectors(drive.Lap);
        if (_drives.Count == MostDrives) _drives.RemoveAt(0);
        _drives.Add(drive);
        Compare();
    }

    private void TakeSectors(TargetLap lap)
    {
        if (!(lap.Time >= _session?.Time)) _session = lap;
        // Where the game tells of none, thirds.
        float[] starts = Info.Track.SectorStarts is { Count: > 1 } known ? [0, .. known.Where(static start => start is > 0 and < 1)] : [0, 1 / 3f, 2 / 3f];
        if (_sectors.Length != starts.Length || _sectors[0].Steps != lap.Steps) _sectors = [.. starts.Select(_ => lap)];
        var isNew = _optimum is null;
        for (var i = 0; i < starts.Length; i++)
        {
            if (!(In(lap, i) < In(_sectors[i], i))) continue;
            (_sectors[i], isNew) = (lap, true);
        }
        if (isNew) _optimum = TargetLap.Joined(_sectors, starts);

        float In(TargetLap one, int sector) => (sector + 1 < starts.Length ? one.SecondsAt(starts[sector + 1]) : one.Time) - one.SecondsAt(starts[sector]);
    }

    private void Compare()
    {
        if (!Race.Track.Ready) return;
        var (target, own, drives, corners, cuts, version, isRace) = (_chosen, Own, _drives.ToArray(), Race.Track.Corners, Race.Track.Cuts(), Race.Track.Version, Race.Session.IsRace);
        Race.InBackground(() =>
        {
            for (var i = 0; i < drives.Length; i++)
                if (drives[i].Version != version) drives[i] = drives[i] with { Passes = TargetReview.PassesOf(drives[i].Lap, drives[i].Marks, corners, cuts), Version = version };
            // Both were driven in the dry. And in a race he has another tank than somebody who drove his one quick lap.
            TargetLap[] others = drives is [.., var last] && !IsWet(last.Record) ? [.. new[] { isRace && target?.Source != TargetSource.OwnBest ? null : target, own }.OfType<TargetLap>().Distinct()] : [];
            return (Found: target is null ? TargetComparison.None : TargetReview.Compare(target, [.. drives.Where(drive => !IsWet(drive.Record))], corners, cuts), Losses: TargetReview.Losses(others, drives, corners, cuts));
        }, result =>
        {
            var found = result.Found;
            if (!ReferenceEquals(target, _chosen) || version != Race.Track.Version) return;
            for (var i = 0; i < _drives.Count; i++)
                if (Array.Find(drives, drive => drive.Lap == _drives[i].Lap) is { } measured) _drives[i] = measured;
            Newest = result.Losses;
            if (target is null) return;
            // After a stop there are too few laps with this tank for a while. What was found before holds until then.
            if (found.Corners.Count == 0 && _found.Corners.Count > 0) return;
            _found = found;
            _cues.Take(found, target.Length);
        });
    }

    // ---- his own best lap ----

    /// <summary>LMU tells the car only when the driver sits in it.</summary>
    private void Recall()
    {
        if (Info is not { Track: { Key.Length: > 0, LengthMetres: > 0 }, PlayerCar.Path.Length: > 0 }) return;
        var key = OwnLapDocument.KeyOf(Info.Sim, Info.Track.Key, Info.PlayerCar.Path);
        _key = key;
        if (Race.Knowledge.Load(key, TargetJson.Default.OwnLapDocument) is not { Steps.Length: > 0 } known || known.Unpack() is not { } lap || !(MathF.Abs(lap.Length - Info.Track.LengthMetres) < TargetLap.SameLength * lap.Length)) return;
        // Out of an old recording that does not tell the version. It counts as today's, so that the next update finds something to compare.
        if (known.GameBuild.Length == 0) Race.Knowledge.Save(key, known = known with { GameBuild = Info.GameBuild }, TargetJson.Default.OwnLapDocument);
        // With another season the car is another one, too: the first clean lap in it is the new measure.
        (Own, _ownIsOld) = (lap, GameUpdate.Between(Info.Sim, known.GameBuild, Info.GameBuild));
        Race.Pedals.Ruler.Learn(lap);
    }

    public override void Store()
    {
        if (_newOwn && _key is { } key && Own is { } own) OwnLapDocument.Keep(Race.Knowledge, key, OwnLapDocument.Pack(own) with { GameBuild = Info.GameBuild });
    }
}
