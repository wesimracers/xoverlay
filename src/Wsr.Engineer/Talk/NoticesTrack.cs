using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Talk;

/// <summary>
/// Groups of faster cars, never a single one: that one is on the panel. Only where everything goes quickly, in a short race and on a short oval, the first
/// two times whoever it is: until then he may not know that they are so much faster. And once per race where it costs least to let them by.
/// </summary>
internal sealed class TrafficNotice() : Notice("traffic")
{
    /// <summary>Seconds before the meeting between which it is worth a word, and between two groups.</summary>
    private const float Farthest = 12, Nearest = 4;
    /// <summary>Seconds. On an oval a prototype needs half a lap for the last second: whoever is told of it when it is there has nothing left to decide.</summary>
    private const float FarthestFirst = 25;
    private const double Between = 300, BetweenFirst = 60, TriesAgain = 15, LookForPlace = 20;
    private const int Group = 3, SmallGroup = 2, FirstTimes = 2, EnoughPasses = 300;
    private double _groupAt, _nextFirst, _nextPlace;
    private int _met;
    private bool _place;

    public override bool IsAboutTraffic => true;
    public override TalkLevel From(int urgency) => urgency <= 2 ? TalkLevel.Quiet : TalkLevel.Normal;

    public override void Reset() => (_groupAt, _nextFirst, _nextPlace, _met, _place) = (double.NegativeInfinity, 0, 0, 0, false);

    public override void Look(RaceState race)
    {
        if (!IsRacing(race))
        {
            Drop();
            return;
        }
        if (_met < FirstTimes && IsQuick(race))
        {
            if (Waits is not null || race.Now < _nextFirst) return;
            foreach (ref readonly var item in race.Traffic.FasterBehind)
            {
                if (item.MeetsIn is not (> Nearest and < FarthestFirst)) continue;
                Want(race, _met == 0 ? "traffic.first" : "traffic.group", item.MeetsIn - Nearest, new(item.Car), forecast: new(item.MeetsIn + 10, Low: item.MeetsIn));
                return;
            }
        }
        else if (race.Now - _groupAt > Between)
            foreach (ref readonly var item in race.Traffic.FasterBehind)
            {
                if (item.GroupSize < (Level == TalkLevel.Talkative ? SmallGroup : Group) || item.MeetsIn is not (> Nearest and < Farthest)) continue;
                Want(race, "traffic.group", item.MeetsIn - Nearest, new(item.Car), forecast: new(item.MeetsIn + 10, Low: item.MeetsIn));
                return;
            }
        if (_place || Waits is not null || race.Now < _nextPlace) return;
        _nextPlace = race.Now + LookForPlace;
        if (race.Prices.Known >= EnoughPasses && race.Track.PlaceAt(race.Prices.CheapestToBePassed()) is var place && place.HasName()) Want(race, "traffic.cheapest", AsLongAsTrue, new(-1, place));
    }

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Call == "traffic.cheapest") _place = true;
        else if (remark.Fate == Fate.Said) (_groupAt, _nextFirst, _met) = (race.Now, race.Now + BetweenFirst, _met + 1);
        else (_groupAt, _nextFirst) = (IsQuick(race) ? _groupAt : race.Now, race.Now + TriesAgain);
    }

    /// <summary>The first of them was there within four seconds of the time he gave.</summary>
    public override Verdict? Judge(RaceState race, Remark remark)
    {
        if (remark.Call == "traffic.cheapest") return null;
        const float play = 4;
        var late = (float)(race.Now - remark.Clock) - remark.Forecast!.Value.Low;
        var isThere = race.Relative.TryRow(remark.Subject.Car, out var row) && row.Interval > -0.2f;
        return !isThere && late < play ? null : MathF.Abs(late) <= play ? true : new Verdict(false, $"{MathF.Abs(late):F0} seconds off", MathF.Abs(late) / play);
    }
}

/// <summary>The cars in front have just become slower somewhere: the driver gets there next.</summary>
internal sealed class GripNotice() : Notice("slippery-places")
{
    /// <summary>Seconds. Nearer than that he feels it himself before the sentence is over.</summary>
    private const float Earliest = 5, NewsFor = 90;
    private const float StillSlower = 0.025f;
    private double _told;

    public override void Reset() => _told = 0;

    public override void Look(RaceState race)
    {
        var there = false;
        foreach (ref readonly var stretch in race.Field.Slippery)
        {
            if (!(stretch.Since > _told) || !IsRacing(race)) continue;
            there = true;
            var (seconds, place) = (SecondsTo(race, stretch.From), race.Track.PlaceAt(stretch.From));
            // Was he there after it began? Then he has felt it himself.
            if (!(seconds > Earliest) || !place.HasName() || race.Now + seconds - LapTime(race) > stretch.Since) continue;
            Want(race, "grip.low", Math.Min(NewsFor, seconds - (Earliest / 2)), new(-1, place), forecast: new(300, Low: stretch.From));
            return;
        }
        if (!there) Drop();
    }

    protected override void Over(RaceState race, Remark remark) => _told = Math.Max(_told, remark.Clock);

    /// <summary>The field was still slower there when he came.</summary>
    public override Verdict? Judge(RaceState race, Remark remark)
    {
        var from = remark.Forecast!.Value.Low;
        return race.Me >= 0 && race.Passed(race.Me, from, out _) ? race.Field.Slow((int)(from * FieldScout.Parts) % FieldScout.Parts) > StillSlower : null;
    }
}

/// <summary>Places that catch many drivers today, and those where this driver has had trouble before or has it again and again today: said once, before he gets there.</summary>
internal sealed class TrapNotice() : Notice("traps")
{
    /// <summary>Seconds. Nearer than that he brakes for it, and a sentence would come too late.</summary>
    private const float Nearest = 9;
    private const float SamePlace = 0.02f;
    /// <summary>Metres behind a corner in which whoever leaves the track has made the mistake in the corner.</summary>
    private const float RunsWide = 200;
    /// <summary>Of each of the two kinds in one session.</summary>
    private const int Most = 3;
    private readonly (Place Where, bool Again)[] _told = new (Place, bool)[Most * 2];
    private int _count;

    public override TalkLevel From(int urgency) => TalkLevel.Normal;

    public override void Reset() => _count = 0;

    public override void Look(RaceState race)
    {
        var session = race.Session;
        var early = !session.IsRace || (session.TimeGone < session.TimeLimit / 3) || race.Frame.PlayerCar.LapsCompleted < race.Finish.LapsTotal / 3;
        if (race.Me < 0 || session.Phase != SessionPhase.Racing || session.Kind == SessionKind.Qualifying || _count == _told.Length || Waits is { Call: "hotspot" } or { Fate: Fate.Speaks }) return;
        // His own weak place comes before those of others, and he hears of it in a fight too: there he makes the mistake.
        if (race.Incidents.Approaching is { } spot && Announce(race, "hotspot", spot.Fraction, urgency: 2, spot.Again ? spot.Today : 0) || Waits is not null || !early) return;
        foreach (ref readonly var trap in race.Field.Traps)
            if (Announce(race, "trap", trap.Fraction, urgency: 3)) return;
    }

    /// <summary>The sentence is over before he is there.</summary>
    /// <param name="today">So many times it has gone wrong for him there today, 0 when that is not the reason.</param>
    private bool Announce(RaceState race, string call, float at, int urgency, int today = 0)
    {
        // "On the straight after turn five, take care" would leave him wondering what of.
        var place = race.Track.CornerBefore(at) is { } corner && LapPlace.Ahead(corner.Exit, at) * race.Track.Length < RunsWide ? race.Track.PlaceAt(corner.Apex) with { Fraction = at } : race.Track.PlaceAt(at);
        if (!place.HasName() || !IsNew(place, today > 0) || SecondsTo(race, at) is not (> Nearest and < IncidentBook.InTime and var seconds)) return false;
        Want(race, call, seconds - (Nearest / 2), new(-1, place, new RaceEvent { Number = today }), urgency: urgency, tries: true);
        return true;
    }

    /// <summary>Two places with the same words are one for him. That it goes wrong again and again today is news also about a place he has heard of.</summary>
    private bool IsNew(Place place, bool again)
    {
        foreach (var (told, toldAgain) in _told.AsSpan(0, _count))
            if ((toldAgain || !again) && (LapPlace.Apart(told.Fraction, place.Fraction) < SamePlace || told with { Fraction = 0 } == place with { Fraction = 0 })) return false;
        return true;
    }

    /// <summary>Without a quiet place this time he says it a lap later.</summary>
    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Fate == Fate.Said && _count < _told.Length) _told[_count++] = (remark.Subject.Place, remark.Subject.Event.Number > 0);
    }
}

/// <summary>The sun will stand in his eyes in a braking zone: once, some laps before.</summary>
internal sealed class SunNotice() : Notice("low-sun")
{
    private const int LapsBefore = 3;
    private bool _told;

    public override TalkLevel From(int urgency) => TalkLevel.Normal;

    public override void Reset() => _told = false;

    public override void Look(RaceState race)
    {
        var next = race.Strategy.Next;
        for (var i = 0; i < next.Count && !_told && IsRacing(race); i++)
            if (next[i].Kind == NextKind.LowSun && next[i].FirstLap - LapOf(race) <= LapsBefore)
            {
                Want(race, "sun.low", AsLongAsTrue);
                return;
            }
        Drop();
    }

    protected override void Over(RaceState race, Remark remark) => _told = true;
}

/// <summary>The wind is strong and blows from behind into a braking zone: once, and again when it has turned.</summary>
internal sealed class WindNotice() : Notice("wind")
{
    /// <summary>Radians, about 60 degrees.</summary>
    private const float Turned = 1;
    private float _toldFrom = float.NaN;

    public override TalkLevel From(int urgency) => TalkLevel.Normal;

    public override void Reset() => _toldFrom = float.NaN;

    public override void Look(RaceState race)
    {
        var isKnown = MathF.Abs(MathF.IEEERemainder(race.Frame.Weather.WindFrom - _toldFrom, MathF.Tau)) < Turned;
        if (race.Weather.WindMatters && !isKnown && Blocks.Tailwind(race) is not null) Want(race, "wind.tail", AsLongAsTrue);
        else Drop();
    }

    protected override void Over(RaceState race, Remark remark) => _toldFrom = race.Frame.Weather.WindFrom;
}

/// <summary>Wet or dry tyres, as all cars of the race show it, and who of his class tries the others first; tyres that cost no time; tyres that come to their end.</summary>
internal sealed class TyreNotice() : Notice("tyres")
{
    /// <summary>Seconds; and what a stop costs until the strategist knows it better.</summary>
    private const float WorthTelling = 5, UsualStop = 60;
    private const int LapsBefore = 2, Several = 3;
    private TyreKind _switch, _maybe;
    private int _freeFor;
    /// <summary>The sectors of which he has heard that the other tyres are quicker there, one bit for each.</summary>
    private int _ready;
    /// <summary>Somebody of his class was seen changing to another kind than his, and how many had it when he heard of them last.</summary>
    private bool _isTried;
    private int _others;

    // public override void Reset() => (_switch, _maybe, _freeFor, _isTried, _others) = (TyreKind.Unknown, TyreKind.Unknown, -1, false, 0);  // 261226-201731 CLA
    public override void Reset() => (_switch, _maybe, _freeFor, _isTried, _others, _ready) = (TyreKind.Unknown, TyreKind.Unknown, -1, false, 0, 0);  // 261226-201731 CLA

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Kind == RaceEventKind.TyresAging && happened.Car == race.Me && IsRacing(race) && Waits is null) Want(race, "tyres.aging", 200);
        if (happened.Kind == RaceEventKind.TyreKindChanged)
        {
            // On the new kind of tyre the question starts afresh.
            // if (happened.Car == race.Me) (_switch, _maybe, _isTried, _others) = (TyreKind.Unknown, TyreKind.Unknown, false, 0);  // 261226-201731 CLA
            if (happened.Car == race.Me) (_switch, _maybe, _isTried, _others, _ready) = (TyreKind.Unknown, TyreKind.Unknown, false, 0, 0);  // 261226-201731 CLA
            else _isTried |= race.SameClass(happened.Car, race.Me) && (TyreKind)happened.Value != race.Tyres.Kind(race.Me);
        }
        // What came while he was in the pits himself he hears a lap later.
        else if (happened.Kind != RaceEventKind.LapCompleted || happened.Car != race.Me) return;
        if (_isTried && _switch == TyreKind.Unknown && IsRacing(race) && !race.Pits[race.Me].InLane) LookAtOthers(race);
    }

    /// <summary>The first ones who try it, and once more when they are several: whether it pays shows some laps later.</summary>
    private void LookAtOthers(RaceState race)
    {
        var others = Blocks.OnOtherTyres(race);
        if (others.Count >= (_others == 0 ? 1 : Several) && _others < Several) Want(race, "rival.tyres", 120, new(others[0]));
    }

    public override void Look(RaceState race)
    {
        if (!IsRacing(race) || race.Pits[race.Me].InLane)
        {
            Drop();
            return;
        }
        var (other, mine) = (race.Weather.Crossover, race.Tyres.Kind(race.Me));
        var (stops, lap) = (race.Strategy.Plan?.Stops, LapOf(race));
        var isReal = other.Active && other.Better != TyreKind.Unknown && mine != TyreKind.Unknown && other.Better != mine && !race.Strategy.OtherTyresPass;
        // Until the next stop, or to the end when none is planned: then changing them costs a whole one.
        var (laps, cost) = stops is [var next, ..] ? (next.Lap - lap + 1, 0) : (race.Finish.LapsToGo, race.Strategy.PitLoss.IsKnown ? race.Strategy.PitLoss.Value : UsualStop);
        if (isReal && other.Trust == Trust.Measured && other.Gain * laps > cost + WorthTelling)
        {
            if (_switch != other.Better) Want(race, "tyres.switch", AsLongAsTrue, forecast: new(400, Low: (float)other.Better));
        }
        // With the stop that comes now he gets them: a doubt about what has been decided helps nobody.
        else if (isReal && other.Trust != Trust.Measured && other.Cars > 0 && !(stops is [var soon, ..] && soon.Lap <= lap + 1 && TyreMark.KindOf(soon.Tyres) == other.Better))
        {
            if (_maybe != other.Better && _switch != other.Better) Want(race, "tyres.maybe", AsLongAsTrue);
        }
        // Before the whole lap is ready one sector is: that is the time to think of the stop. Each of them once.
        else if (!isReal && _switch == TyreKind.Unknown && (Blocks.SplitOf(race).Ready & ~_ready) != 0) Want(race, "tyres.sectors", AsLongAsTrue);
        // Only when all four are free, as on the card: "take new tyres" and then an order without them would be two answers.
        else if (stops is [{ Tyres: TyreMark.Unknown } stop, ..] && race.Strategy.TakesTyres(stop) && stop.Lap - lap <= LapsBefore && _freeFor != race.Pits[race.Me].RealStops) Want(race, "tyres.free", AsLongAsTrue);
        else if (Waits is not { Call: "tyres.aging" or "rival.tyres" }) Drop();
    }

    protected override void Over(RaceState race, Remark remark)
    {
        var better = race.Weather.Crossover.Better;
        if (remark.Call == "tyres.switch") _switch = better;
        if (remark.Call == "tyres.maybe") _maybe = better;
        if (remark.Call == "tyres.sectors") _ready |= Blocks.SplitOf(race).Ready;
        if (remark.Call == "tyres.free") _freeFor = race.Pits[race.Me].RealStops;
        if (remark.Call == "rival.tyres") _others = Blocks.OnOtherTyres(race).Count;
    }

    /// <summary>Some minutes later the others still show the same.</summary>
    public override Verdict? Judge(RaceState race, Remark remark)
    {
        if (!IsDue(race, remark)) return null;
        var now = race.Weather.Crossover;
        return now.Trust != Trust.Measured || now.Better == TyreKind.Unknown ? null : (float)now.Better == remark.Forecast!.Value.Low;
    }
}

/// <summary>Rain that begins and ends, a track that dries or gets wetter, what race control says about it.</summary>
internal sealed class WeatherNotice() : Notice("weather")
{
    /// <summary>One shower is one piece of news: it brings rain, a wet track and wet tyres within minutes.</summary>
    private const double OneStory = 240, AfterTheStart = 300, AskAgain = 600;
    /// <summary>Seconds. A road needs long to dry, and between two showers it looks for some minutes as if it did; and after so long without a change one is news again.</summary>
    private const double ReallyDries = 240, LongSteady = 600;
    private const float SoonIs = 900, Play = 300;
    /// <summary>When he has spoken of the weather, and for which session time he has told rain.</summary>
    private double _toldAt, _rainAt;
    /// <summary>Where the track goes and since when, and what he believes about it: what he was told, or has seen himself at the start.</summary>
    private TrackTrend _trend, _believes;
    private double _trendSince, _nextAsk, _rainsSince;
    /// <summary>The last he has heard is that the rain has stopped.</summary>
    private bool _isOver;

    /// <summary>Somebody can understand a forecast he reads aloud.</summary>
    public bool CanListen { get; set; }

    public override TalkLevel From(int urgency) => urgency <= 2 ? TalkLevel.Quiet : TalkLevel.Normal;

    public override void Reset() => (_toldAt, _rainAt, _trend, _believes, _trendSince, _nextAsk, _rainsSince, _isOver) = (double.NegativeInfinity, double.NaN, TrackTrend.Unknown, TrackTrend.Unknown, 0, 0, 0, false);

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Kind == RaceEventKind.RainStarted) _rainsSince = race.Now;
        // A few drops more after "the rain has stopped", and then the same words again: nobody has missed them.
        if (happened.Kind == RaceEventKind.RainStopped && _isOver && race.Now - _rainsSince < OneStory) return;
        var call = happened.Kind switch { RaceEventKind.RainStarted => "rain.start", RaceEventKind.RainStopped => "rain.stop", RaceEventKind.DeclaredWet or RaceEventKind.DeclaredDry => "weather.declared", _ => "" };
        // What race control allows is more than what he sees on the screen himself.
        if (call.Length > 0 && race.Me >= 0 && (race.Now - _toldAt > OneStory || call == "weather.declared")) Want(race, call, 90, new(-1, Event: happened));
    }

    public override void Look(RaceState race)
    {
        if (race.Me < 0) return;
        // On the last lap nobody can do anything about it any more.
        if (race.Session.IsRace && (race.Finish.LastLap || race.Laps[race.Me].Finished))
        {
            Drop();
            return;
        }
        var trend = race.Weather.Track;
        if (trend != TrackTrend.Unknown && trend != _trend) (_trend, _trendSince) = (trend, race.Now);
        if (_believes == TrackTrend.Unknown || (trend == TrackTrend.Steady && race.Now - _trendSince > LongSteady)) _believes = trend;
        if (Waits is not null) return;
        if (trend is TrackTrend.Drying or TrackTrend.GettingWetter && trend != _believes && (trend == TrackTrend.GettingWetter || race.Now - _trendSince > ReallyDries) && race.Now - _toldAt > OneStory && race.Frame.Weather.Wetness > 1)
            Want(race, trend == TrackTrend.Drying ? "track.drying" : "track.wetter", 120);
        // A game may renew its forecast every minute: it is the same rain.
        else if (race.Weather is { ForecastTrust: Trust.Estimated, RainIn: > 0 and < SoonIs and var seconds } && !(Math.Abs(race.Frame.SessionTime + seconds - _rainAt) < Play)) Want(race, "rain.coming", 200, forecast: new(seconds + Play, Low: seconds));
        else if (CanListen && race.Now >= _nextAsk && MayRain(race)) Want(race, "rain.read-forecast", 300);
    }

    /// <summary>iRacing keeps its forecast to itself. The driver can read it aloud on the grid, or when the first laps are over.</summary>
    private static bool MayRain(RaceState race) => race.Frame.Sim == Sim.IRacing && race.Session.IsRace && race.Weather.Forecast.Count == 0
        && (race.Session.Phase < SessionPhase.Formation || race.Session.TimeGone > AfterTheStart) && race.Frame.Weather is { Wetness: >= 2 } or { Rain: > 0 };

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Call == "rain.coming") _rainAt = race.Frame.SessionTime + race.Weather.RainIn;
        else if (remark.Call == "rain.read-forecast") _nextAsk = remark.Fate == Fate.HeldBack ? race.Now + AskAgain : double.PositiveInfinity;
        else
        {
            _toldAt = race.Now;
            if (remark.Fate == Fate.Said && remark.Call is "rain.start" or "rain.stop") _isOver = remark.Call == "rain.stop";
            if (remark.Call is "track.drying" or "track.wetter") _believes = remark.Call == "track.drying" ? TrackTrend.Drying : TrackTrend.GettingWetter;
        }
    }

    public override Verdict? Judge(RaceState race, Remark remark) =>
        !race.Weather.Raining ? IsDue(race, remark) ? new Verdict(false, "it stayed dry", 1) : null
            : (float)(race.Now - remark.Clock) - remark.Forecast!.Value.Low is var late && MathF.Abs(late) <= Play ? true : new Verdict(false, $"{MathF.Abs(late) / 60:F0} minutes off", MathF.Abs(late) / Play);
}
