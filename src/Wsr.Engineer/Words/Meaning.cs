using System.Collections.Concurrent;
using System.Collections.Frozen;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>What a number is about. A fact gets it from its path, a sentence from its words; the names are those of the lists in Data.</summary>
[Flags]
internal enum Subject : ulong
{
    None = 0,
    /// <summary>The next cars for position, the leader, the next cars on the road, and up to seven others from look-ups.</summary>
    Ahead = 1, Behind = 2, Leader = 4, RoadAhead = 8, RoadBehind = 0x800_0000_0000, Car1 = 0x1000_0000_0000_0000, Car2 = 0x2000_0000_0000_0000, Car3 = 0x4000_0000_0000_0000, Car4 = 0x200_0000_0000_0000,
    Car5 = 0x8_0000_0000_0000, Car6 = 0x400_0000_0000_0000, Car7 = 0x800_0000_0000_0000,
    /// <summary>Traffic, not a rival.</summary>
    Road = RoadAhead | RoadBehind,
    Fuel = 0x10, Energy = 0x20, Tyres = 0x40, Stop = 0x80, Air = 0x100, Track = 0x200, Rain = 0x400, Wind = 0x800, Incidents = 0x1000, Penalty = 0x2000, Catch = 0x4000,
    /// <summary>The running lap.</summary>
    Now = 0x8000,
    Last = 0x1_0000, Best = 0x2_0000, Pace = 0x4_0000, Ideal = 0x8_0000,
    Left = 0x10_0000, Short = 0x20_0000, Spare = 0x40_0000, Add = 0x80_0000, Tank = 0x100_0000, Use = 0x200_0000, Save = 0x400_0000, Stint = 0x800_0000, GoodFor = 0x1000_0000, ToGo = 0x2000_0000,
    Total = 0x4000_0000, Limit = 0x8000_0000,
    /// <summary>So many until now, not left: "you're on nine points", "he has made two stops".</summary>
    SoFar = 0x80_0000_0000,
    Overall = 0x1_0000_0000, Net = 0x2_0000_0000, AfterStop = 0x4_0000_0000, InClass = 0x8_0000_0000,
    Gained = 0x10_0000_0000, Lost = 0x20_0000_0000, Cost = 0x40_0000_0000,
    Change = 0x100_0000_0000, Faster = 0x200_0000_0000,
    LeftFront = 0x1000_0000_0000, RightFront = 0x2000_0000_0000, LeftRear = 0x4000_0000_0000, RightRear = 0x8000_0000_0000, Worst = 0x1_0000_0000_0000,
    /// <summary>Of tyres, words name an axle or a side; together they are one wheel.</summary>
    Front = LeftFront | RightFront, Rear = LeftRear | RightRear, LeftSide = LeftFront | LeftRear, RightSide = RightFront | RightRear,
    /// <summary>"Faltam nove voltas": to go in the race, short of fuel, left until a penalty. The topic decides.</summary>
    Lacking = 0x400_0000_0000,
    /// <summary>What a lap may use, not how much less that is: "fuel target is 2.9" and "save 0.2 a lap".</summary>
    Target = 0x4_0000_0000_0000,
    /// <summary>How long ago something has happened: these seconds are no gap.</summary>
    Ago = 0x2_0000_0000_0000,
    Chance = 0x10_0000_0000_0000, Opens = 0x20_0000_0000_0000, Closes = 0x40_0000_0000_0000, Later = 0x80_0000_0000_0000, Earlier = 0x100_0000_0000_0000,
    /// <summary>A path with a word nobody has explained here, or a number of the driver's own order: it can only be said through its {path}.</summary>
    Unknown = 0x8000_0000_0000_0000,
}

/// <summary>What words claim without a number. Two claims of one group cannot be true together.</summary>
[Flags]
internal enum Claim : ulong
{
    None = 0,
    Closing = 1, Growing = 2, Steady = 4, Gaining = 8, Losing = 0x10,
    MeFaster = 0x20, HimFaster = 0x40, Equal = 0x80, FasterNow = 0x100, SlowerNow = 0x200,
    Drying = 0x400, Wetter = 0x800, SteadyTrack = 0x1000,
    /// <summary>It rains or it will; it has stopped or it will not; it rains at this moment.</summary>
    Raining = 0x2000, RainOver = 0x4000, RainsNow = 0x4_0000_0000_0000,
    TrackDry = 0x8000, TrackWet = 0x1_0000,
    ShortNow = 0x2_0000, Enough = 0x4_0000,
    BoxNow = 0x8_0000, StayOut = 0x10_0000,
    Push = 0x20_0000, SaveNow = 0x40_0000,
    Slicks = 0x80_0000, Wets = 0x100_0000,
    PlacesGained = 0x200_0000, PlacesLost = 0x400_0000,
    Leading = 0x800_0000, FinalLap = 0x1000_0000,
    Caution = 0x2000_0000, Yellow = 0x4000_0000, RedFlag = 0x8000_0000, Green = 0x1_0000_0000, Blue = 0x2_0000_0000,
    InPits = 0x4_0000_0000, NotInPits = 0x8_0000_0000,
    MyPaceUp = 0x10_0000_0000, MyPaceDown = 0x20_0000_0000, MyPaceSteady = 0x40_0000_0000,
    DriveThrough = 0x80_0000_0000, StopAndGo = 0x100_0000_0000,
    Damaged = 0x200_0000_0000, NoDamage = 0x400_0000_0000,
    StopAgain = 0x800_0000_0000, NoMoreStops = 0x1000_0000_0000, BoxNext = 0x2000_0000_0000, BoxLater = 0x4000_0000_0000,
    Softs = 0x8000_0000_0000, Mediums = 0x1_0000_0000_0000, Hards = 0x2_0000_0000_0000,
    HasPenalty = 0x8_0000_0000_0000, Disqualified = 0x10_0000_0000_0000, RaceOver = 0x20_0000_0000_0000,
    Punctured = 0x40_0000_0000_0000, EngineTrouble = 0x80_0000_0000_0000, TyresGone = 0x100_0000_0000_0000,
    /// <summary>One of the two is a lap down; a car is out of the race.</summary>
    LapApart = 0x200_0000_0000_0000, Retired = 0x400_0000_0000_0000,
    TakeTyres = 0x800_0000_0000_0000, KeepTyres = 0x1000_0000_0000_0000,
    /// <summary>It will not rain: only a forecast shows that.</summary>
    StaysDry = 0x2000_0000_0000_0000,
}

internal enum Rounding : byte { Nearest, Down, Up, WholeUp }

internal enum Counted : byte { Something, Stops, Cars, Laps, Changes }

/// <summary>Reads what a fact is about out of its path, "ahead.gap_s" or "fuel.short_laps".</summary>
internal static class Meaning
{
    public const Subject OtherCars = Subject.Car1 | Subject.Car2 | Subject.Car3 | Subject.Car4 | Subject.Car5 | Subject.Car6 | Subject.Car7;
    public const Subject Who = Subject.Ahead | Subject.Behind | Subject.Leader | Subject.RoadAhead | Subject.RoadBehind | OtherCars;
    public const Subject Topic = Subject.Fuel | Subject.Energy | Subject.Tyres | Subject.Stop | Subject.Air | Subject.Track | Subject.Rain | Subject.Wind | Subject.Incidents | Subject.Penalty | Subject.Now;
    public const Subject WhichLap = Subject.Last | Subject.Best | Subject.Pace | Subject.Ideal;
    public const Subject Amount = Subject.Left | Subject.Short | Subject.Spare | Subject.Add | Subject.Tank | Subject.Use | Subject.Save |
        Subject.Stint | Subject.GoodFor | Subject.ToGo | Subject.Total | Subject.Limit | Subject.SoFar | Subject.Lacking | Subject.Target;
    /// <summary>Said with these, "a lap" is a number.</summary>
    public const Subject Counting = Amount & ~(Subject.Save | Subject.Add | Subject.Use | Subject.Tank | Subject.Target);
    public const Subject WhichPlace = Subject.Overall | Subject.Net | Subject.AfterStop | Subject.InClass;
    public const Subject Move = Subject.Gained | Subject.Lost | Subject.Cost;
    public const Subject Rate = Subject.Change | Subject.Faster;
    public const Subject Wheel = Subject.LeftFront | Subject.RightFront | Subject.LeftRear | Subject.RightRear | Subject.Worst;
    public const Subject Edge = Subject.Opens | Subject.Closes;
    public const Subject Side = Subject.Later | Subject.Earlier;
    public static readonly Subject[] Groups = [Who, Topic, WhichLap, Amount, WhichPlace, Move, Rate, Wheel, Edge, Side];

    /// <summary>Claims that exclude each other. The first is the one that depends on which car is meant.</summary>
    public static readonly Claim[] Opposites =
    [
        Claim.Closing | Claim.Growing | Claim.Steady, Claim.MeFaster | Claim.HimFaster | Claim.Equal, Claim.InPits | Claim.NotInPits, Claim.Drying | Claim.Wetter | Claim.SteadyTrack, Claim.Raining | Claim.RainOver | Claim.RainsNow,
        Claim.TrackDry | Claim.TrackWet, Claim.ShortNow | Claim.Enough, Claim.BoxNow | Claim.StayOut, Claim.Push | Claim.SaveNow, Claim.Slicks | Claim.Wets,
        Claim.Softs | Claim.Mediums | Claim.Hards, Claim.PlacesGained | Claim.PlacesLost,
        Claim.MyPaceUp | Claim.MyPaceDown | Claim.MyPaceSteady, Claim.DriveThrough | Claim.StopAndGo, Claim.Damaged | Claim.NoDamage, Claim.StopAgain | Claim.NoMoreStops, Claim.BoxNext | Claim.BoxLater, Claim.TakeTyres | Claim.KeepTyres,
        Claim.Leading, Claim.FinalLap, Claim.Caution, Claim.Yellow, Claim.RedFlag, Claim.Green, Claim.Blue,
    ];

    private static readonly ConcurrentDictionary<string, Subject> Known = new();

    /// <summary>Words of a path that say what the number is about.</summary>
    private static readonly FrozenDictionary<string, Subject> Words = new Dictionary<string, Subject>
    {
        ["ahead"] = Subject.Ahead, ["behind"] = Subject.Behind, ["leader"] = Subject.Leader, ["leaders"] = Subject.Leader,
        ["fuel"] = Subject.Fuel, ["energy"] = Subject.Energy, ["tyres"] = Subject.Tyres, ["tyre"] = Subject.Tyres, ["tread"] = Subject.Tyres,
        ["stop"] = Subject.Stop, ["pit"] = Subject.Stop, ["stops"] = Subject.Stop,
        ["air"] = Subject.Air, ["track"] = Subject.Track, ["rain"] = Subject.Rain, ["forecast"] = Subject.Rain, ["wind"] = Subject.Wind, ["limits"] = Subject.Incidents, ["points"] = Subject.Incidents, ["penalty"] = Subject.Penalty,
        ["catch"] = Subject.Catch, ["meets"] = Subject.Catch, ["last"] = Subject.Last, ["best"] = Subject.Best, ["pace"] = Subject.Pace, ["ideal"] = Subject.Ideal,
        ["left"] = Subject.Left, ["short"] = Subject.Short, ["spare"] = Subject.Spare, ["add"] = Subject.Add, ["fillto"] = Subject.Add, ["tank"] = Subject.Tank, ["use"] = Subject.Use, ["save"] = Subject.Save, ["target"] = Subject.Target, ["stint"] = Subject.Stint,
        ["used"] = Subject.Stint, ["good"] = Subject.GoodFor, ["togo"] = Subject.ToGo, ["total"] = Subject.Total, ["limit"] = Subject.Limit,
        ["all"] = Subject.Overall, ["net"] = Subject.Net, ["now"] = Subject.AfterStop, ["gained"] = Subject.Gained, ["won"] = Subject.Gained, ["lost"] = Subject.Lost,
        ["loss"] = Subject.Cost, ["costs"] = Subject.Cost, ["change"] = Subject.Change, ["faster"] = Subject.Faster, ["better"] = Subject.Faster, ["maybe"] = Subject.Faster,
        ["lf"] = Subject.LeftFront | Subject.Tyres, ["rf"] = Subject.RightFront | Subject.Tyres,
        ["lr"] = Subject.LeftRear | Subject.Tyres, ["rr"] = Subject.RightRear | Subject.Tyres, ["worst"] = Subject.Worst | Subject.Tyres,
        ["chance"] = Subject.Chance, ["sure"] = Subject.Chance, ["from"] = Subject.Opens, ["to"] = Subject.Closes, ["until"] = Subject.Closes, ["ends"] = Subject.Closes, ["least"] = Subject.Closes, ["later"] = Subject.Later, ["then"] = Subject.Later, ["earlier"] = Subject.Earlier, ["ago"] = Subject.Ago,
    }.ToFrozenDictionary();

    /// <summary>Words of a path that add nothing: units, and what the kind already says.</summary>
    private static readonly FrozenSet<string> Plain = FrozenSet.ToFrozenSet(
    [
        "s", "l", "gal", "pct", "c", "f", "kmh", "mph", "m", "mm", "deg", "min", "per", "lap", "laps", "time", "gap", "place", "me", "session",
        "weather", "car", "cars", "name", "class", "in", "on", "by", "for", "at",
        "where", "marked", "damp", "call", "trend", "kind", "if", "of", "event", "apart", "corner", "targetcorner", "againsttarget", "everywhere", "inside", "brake", "throttle", "phase", "test", "run", "count", "ratio", "role", "problem", "tracklimit", "places", "since", "start", "plan", "gear", "my", "result", "bill", "lane", "may", "be", "gone", "goal", "switched", "habit", "trouble", "races", "tip", "is", "do", "briefly", "again", "after", "this", "passed", "rhythm", "even", "within", "first", "whole", "just", "before", "less", "more", "same", "level", "slip", "wide", "lately",
    ]);

    /// <summary>What a word of ours in the sheet proves, by its text and the last two, one or no words of its path.</summary>
    private static readonly FrozenDictionary<string, Claim> Proves = new Dictionary<string, Claim>
    {
        ["closing"] = Claim.Closing, ["growing"] = Claim.Growing, ["gap trend steady"] = Claim.Steady, ["gap since same"] = Claim.Steady, ["pace trend steady"] = Claim.MyPaceSteady, ["weather trend steady"] = Claim.SteadyTrack,
        ["faster me"] = Claim.MeFaster, ["faster him"] = Claim.HimFaster, ["faster equal"] = Claim.Equal,
        ["drying"] = Claim.Drying, ["wetter"] = Claim.Wetter, ["rain yes"] = Claim.Raining | Claim.RainsNow, ["rain no"] = Claim.RainOver, ["trend faster"] = Claim.MyPaceUp, ["trend slower"] = Claim.MyPaceDown,
        ["track dry"] = Claim.TrackDry, ["track mostly dry"] = Claim.TrackDry | Claim.TrackWet, ["track very lightly wet"] = Claim.TrackWet,
        ["track lightly wet"] = Claim.TrackWet, ["track moderately wet"] = Claim.TrackWet,
        ["track very wet"] = Claim.TrackWet, ["track extremely wet"] = Claim.TrackWet, ["enough yes"] = Claim.Enough, ["enough no"] = Claim.ShortNow, ["call box"] = Claim.BoxNow, ["call stay out"] = Claim.StayOut,
        ["call push"] = Claim.Push, ["call save"] = Claim.SaveNow, ["why reaches flag"] = Claim.NoMoreStops,
        ["tyre dry"] = Claim.Slicks, ["tyre soft"] = Claim.Slicks | Claim.Softs, ["tyre medium"] = Claim.Slicks | Claim.Mediums, ["tyre hard"] = Claim.Slicks | Claim.Hards, ["tyre wet"] = Claim.Wets,
        ["flag yellow"] = Claim.Yellow, ["flag caution"] = Claim.Caution, ["flag red"] = Claim.RedFlag,
        ["flag green"] = Claim.Green, ["flag blue"] = Claim.Blue,
        ["flag green next"] = Claim.Green, ["phase green"] = Claim.Green, ["phase neutralised"] = Claim.Caution,
        ["flag black"] = Claim.BoxNow | Claim.HasPenalty, ["flag repair"] = Claim.BoxNow, ["flag disqualified"] = Claim.BoxNow | Claim.Disqualified, ["status disqualified"] = Claim.Disqualified, ["end disqualified"] = Claim.Disqualified,
        ["status has a penalty"] = Claim.HasPenalty, ["what penalty given"] = Claim.HasPenalty, ["status must repair"] = Claim.Damaged, ["damaged yes"] = Claim.Damaged,
        ["phase finished"] = Claim.RaceOver, ["phase the first have finished"] = Claim.RaceOver, ["finished yes"] = Claim.RaceOver, ["what chequered flag"] = Claim.RaceOver, ["end finished"] = Claim.RaceOver,
        ["same class a lap down"] = Claim.LapApart, ["same class a lap up"] = Claim.LapApart, ["laps down"] = Claim.LapApart, ["laps up"] = Claim.LapApart, ["status out of the race"] = Claim.Retired, ["what retired"] = Claim.Retired, ["declared wet"] = Claim.TrackWet | Claim.Wets, ["declared dry"] = Claim.TrackDry, ["not now wet"] = Claim.TrackWet, ["level yes"] = Claim.Equal,
        ["me yes"] = Claim.Leading, ["forecast dry"] = Claim.RainOver | Claim.StaysDry, ["pits lane"] = Claim.InPits, ["pits box"] = Claim.InPits,
        ["pits out lap"] = Claim.InPits, ["pits no"] = Claim.NotInPits,
        ["kind drive through"] = Claim.DriveThrough, ["kind stop and go"] = Claim.StopAndGo, ["body yes"] = Claim.Damaged,
        ["ahead role slower class"] = Claim.MeFaster | Claim.Closing, ["behind role faster class"] = Claim.HimFaster | Claim.Closing,
        ["ahead role faster class"] = Claim.HimFaster | Claim.Growing, ["behind role slower class"] = Claim.MeFaster | Claim.Growing,
        ["body heavy"] = Claim.Damaged, ["repair yes"] = Claim.Damaged, ["body no"] = Claim.NoDamage, ["body none"] = Claim.NoDamage,
    }.ToFrozenDictionary();

    /// <param name="words">A path, or its last part. The sheets use the same few hundred again and again.</param>
    public static Subject Of(string words) => Known.GetOrAdd(words, static words => Read(words));

    private static Subject Read(string words)
    {
        var subject = Subject.None;
        foreach (var word in Parts(words))
            if (Words.TryGetValue(word, out var known)) subject |= known;
            else if (!Plain.Contains(word)) subject |= Subject.Unknown;
        // "He brakes later" is "you brake earlier": which way it is, SentenceCheck.CheckTarget reads in the words around.
        if (words.StartsWith("target_corner", StringComparison.Ordinal)) subject &= ~Side;
        // Of an event that is all there is to know: whose it was stands in its words. And "nobody_behind" is no car behind.
        return subject.HasFlag(Subject.Ago) ? Subject.Ago : subject.HasFlag(Subject.Unknown) ? subject & ~Who : subject;
    }

    /// <summary>What this fact proves about direction, order and conditions.</summary>
    public static Claim ProvenBy(in Fact fact)
    {
        if (fact.Kind == FactKind.Word)
        {
            var text = fact.Text.Replace('_', ' ');
            // A fast repair that is left is no damage: in iRacing it is there in nearly every race.
            var key = IsTyre(fact.Path) ? "tyre" : fact.Path == "damage.fast_repair" ? "" : Parts(fact.Path)[^1];
            if (key == "tyre" || !(Proves.TryGetValue(text, out var claim) || Proves.TryGetValue($"{string.Join(' ', Parts(fact.Path)[^2..])} {text}", out claim))) claim = Proves.GetValueOrDefault($"{key} {text}");
            return claim | fact.Path switch
            {
                "session.last_lap" when text == "yes" => Claim.FinalLap, "damage.flat_tyre" => Claim.Punctured | Claim.BoxNow, "damage.engine" => Claim.EngineTrouble,
                "stop.new_tyres_cost_no_time" => Claim.TakeTyres,
                _ when IsTyre(fact.Path) && fact.Path.Split('.', '_')[0] is "stop" or "pit" or "plan" => text == "keep" ? Claim.KeepTyres : Claim.TakeTyres,
                _ => fact.Path.StartsWith("penalty.", StringComparison.Ordinal) ? Claim.HasPenalty : Claim.None,
            };
        }
        var subject = Of(fact.Path);
        var proven = subject.HasFlag(Subject.Catch) ? Claim.Closing : Claim.None;
        if (float.IsNaN(fact.Value)) return proven;
        if (fact.Kind is FactKind.Laps or FactKind.Litres or FactKind.Percent or FactKind.Share && subject.HasFlag(Subject.Short) && fact.Value > 0) proven |= Claim.ShortNow;
        if (fact.Kind is FactKind.Laps or FactKind.Litres or FactKind.Percent or FactKind.Share && subject.HasFlag(Subject.Spare)) proven |= Claim.Enough;
        if (fact.Kind == FactKind.Places && fact.Value > 0) proven |= subject.HasFlag(Subject.Gained) ? Claim.PlacesGained : subject.HasFlag(Subject.Lost) ? Claim.PlacesLost : Claim.None;
        if (fact.Kind == FactKind.Place && fact.Value == 1 && (subject & ~Subject.Overall) == 0) proven |= Claim.Leading;
        if (fact.Kind == FactKind.Minutes && (subject & ~Subject.Opens) == Subject.Rain) proven |= Claim.Raining;
        if (fact.Kind == FactKind.Laps && subject == Subject.ToGo && fact.Value <= 1) proven |= Claim.FinalLap;
        // So little is left of them that a driver calls them gone.
        const float gone = 0.35f, lastLaps = 3, unlikely = 0.2f;
        if (fact.Kind == FactKind.Share && subject == (Subject.Rain | Subject.Chance) && fact.Value < unlikely) proven |= Claim.StaysDry;
        if (subject.HasFlag(Subject.Tyres) && (fact.Kind == FactKind.Share && fact.Value <= gone || fact.Kind == FactKind.Laps && subject.HasFlag(Subject.GoodFor) && fact.Value <= lastLaps)) proven |= Claim.TyresGone;
        if (fact.Kind == FactKind.Laps && Parts(fact.Path).Contains("apart")) proven |= Claim.LapApart;
        if (Parts(fact.Path) is ["againsttarget" or "targetcorner" or "leaders", var difference, ..]) proven |= difference switch { "won" or "slower" => Claim.MeFaster, "lost" or "faster" => Claim.HimFaster, _ => Claim.None };
        if (fact.Path == "stop.in_laps") proven |= fact.Value <= 1 ? Claim.BoxNext : Claim.BoxLater;
        if (fact.Kind == FactKind.Count && subject == (Subject.Stop | Subject.Left)) proven |= fact.Value > 0 ? Claim.StopAgain : Claim.NoMoreStops;
        return proven;
    }

    public static Rounding RoundingOf(string path)
    {
        var subject = Of(path);
        return subject.HasFlag(Subject.ToGo) ? Rounding.WholeUp
            : (subject & (Subject.Short | Subject.Add | Subject.Save)) != 0 ? Rounding.Up
            : (subject & (Subject.Left | Subject.Spare | Subject.GoodFor | Subject.Target)) != 0 ? Rounding.Down : Rounding.Nearest;
    }

    /// <summary>Fuel that he shall save, in litres.</summary>
    public static bool IsToSave(string path) => Of(path).HasFlag(Subject.Save) && !IsImperial(path);

    public static bool IsImperial(string path) => Parts(path) is [.., "gal" or "f" or "mph"] or [.., "gal", "per", "lap"];

    public static Counted CountedBy(string path)
    {
        foreach (var word in Parts(path))
            if (word switch { "stops" => Counted.Stops, "cars" => Counted.Cars, "laps" => Counted.Laps, "changes" => Counted.Changes, _ => Counted.Something } is not Counted.Something and var counted) return counted;
        return Counted.Something;
    }

    /// <summary>"Dry" is a track or a tyre: the path decides which word the driver hears.</summary>
    public static string VocabularyKey(in Fact fact) => (IsTyre(fact.Path) ? "tyre " : "") + fact.Text.Replace('_', ' ');

    /// <summary>Texts of the game that are said as they are: the name of a driver or of a class.</summary>
    public static bool IsName(in Fact fact) => Parts(fact.Path)[^1] is "name" or "class";

    /// <summary>"Turn five: you brake early" and not "in turn five".</summary>
    public static bool IsOnlyItsName(string path) => path == "tip.corner";

    /// <summary>On every lap he hears "twenty-seven seven": the minute he knows, except the first time.</summary>
    public static bool LeavesMinuteOut(string path, bool brief) => path == "lap.time" || (brief && path != "lap.whole_time");

    public static bool IsCarNumber(in Fact fact) => Parts(fact.Path)[^1] == "car" && fact.Text.Length > 0 && char.IsAsciiDigit(fact.Text[0]);

    public static Subject Group(Subject subject)
    {
        // "Front left" is an axle and a side: they do not compete.
        if (subject is Subject.Front or Subject.Rear) return Subject.Front;
        if (subject is Subject.LeftSide or Subject.RightSide) return Subject.LeftSide;
        foreach (var group in Groups) if ((group & subject) != 0) return group;
        return subject;
    }

    /// <summary>Its text is a kind of tyre. Of the flat one it is the wheel.</summary>
    private static bool IsTyre(string path) => path != "damage.flat_tyre" && (path.EndsWith("tyre", StringComparison.Ordinal) || path.EndsWith("tyres", StringComparison.Ordinal) || path == "tyres.kind");

    /// <summary>Of a list of blocks, "corner_1", "target_corner_1", "leaders_1", "switched_1" and "forecast_2", and of the bill against a car the number says nothing. Of one of many laps it does.</summary>
    private static string[] Parts(string path)
    {
        var dot = path.IndexOf('.', StringComparison.Ordinal);
        if (dot > 1 && char.IsAsciiDigit(path[dot - 1]) && path.LastIndexOf('_', dot) is > 0 and var number && path[..number] is "corner" or "target_corner" or "forecast" or "bill" or "leaders" or "switched") path = path[..number] + path[dot..];
        // Points for track limits are points, not a limit, and say nothing about the track. A target lap is no target for the fuel.
        return path.Replace("to_go", "togo", StringComparison.Ordinal).Replace("fill_to", "fillto", StringComparison.Ordinal).Replace("track_limit", "tracklimit", StringComparison.Ordinal)
            .Replace("target_corner", "targetcorner", StringComparison.Ordinal).Replace("against_target", "againsttarget", StringComparison.Ordinal).Split('.', '_');
    }
}
