using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Talk;

/// <summary>
/// A lap is a conversation. After the line he says what the lap was and which one place has cost most, with the reason; shortly before that place he reminds of it, and behind
/// it he says whether it has worked. He stays with one place until it has worked, for three tries, or until another one costs clearly more. In a race he begins with a place only
/// every third lap, tries it twice, and measures against the leaders of the class too.
/// <para>
/// He says only what was measured: the newest lap against the quickest pass of every corner, see <see cref="TargetBoard.Newest"/>, and the next pass by the clock of the race.
/// How much he says of it is decided here: it uses up nothing of the share of the others, and they nothing of this.
/// </para>
/// </summary>
internal sealed class TipNotice() : Notice("coaching")
{
    private const string LapAlone = "lap.time", LapAndPlace = "lap.tip", LapAndNews = "lap.better", LapAndLeaders = "lap.leaders", ToTheLeaders = "coach.leaders", PlaceAlone = "tip.what",
        Reminder = "tip.now", Better = "tip.better", Same = "tip.same", TooMuch = "tip.deep";
    /// <summary>
    /// Seconds in one corner: what is worth a word, on this lap and lately; a slip that explains a lap; what is no way to take a corner any more but an accident, and he knows of it;
    /// what another place has to cost more before he changes to it; what a driver can feel; and what is left of it when it has worked.
    /// </summary>
    private const float WorthTelling = 0.1f, Slip = 0.3f, Accident = 2, ClearlyMore = 0.1f, Felt = 0.05f, Worked = 0.08f;
    /// <summary>To the leaders of the class: a lap in both places together, and how near two places are one, as a share of the lap.</summary>
    private const float WorthTellingInAll = 0.2f, SamePlace = 0.04f;
    private const int Tries = 3, SameCornerAfter = 6, LeadersAgain = 12;
    /// <summary>In a race, where every lap is a little quicker while the tank gets empty, a best lap is news only now and then.</summary>
    private const int TriesInRace = 2, LapsBetweenInRace = 3, BestLapsBetween = 5;
    /// <summary>Seconds. The comparison needs a moment after the line; the time of a lap is news for so long at least, in qualifying until he slows down; and right after he has spoken of a place he reminds of nothing.</summary>
    private const double Patience = 1.5, News = 35, UntilHeSlows = 1500, JustSaid = 8;
    /// <summary>
    /// Seconds before the place: from there on the voice can make the reminder ready; what has not been said by then is said there; and nearer than that he hears of it only
    /// after he has been there once more. Behind the place the driver knows for so long what is meant.
    /// </summary>
    private const float RemindFrom = 25, SayItThere = 7, TooSoon = 9, RightAfter = 9;
    /// <summary>Seconds that a reminder takes, and metres behind the corner where its time is taken: he is on the straight, and it is still about this corner.</summary>
    private const float ShortWord = 2.5f, BehindIt = 60;

    /// <summary>What they work on.</summary>
    private sealed class Open(TargetLoss loss, Place place, float from, float end, float brakes)
    {
        public Place Place => place;
        public TargetLoss Loss { get; set; } = loss;
        /// <summary>The piece of the lap that is timed, from before the braking to a little behind the corner, and where he begins to brake.</summary>
        public float From => from;
        public float End => end;
        public float Brakes => brakes;
        public int Tried { get; set; }
        /// <summary>When he has heard of it last.</summary>
        public double SaidAt { get; set; } = double.NegativeInfinity;
        public bool IsReminded { get; set; }
        /// <summary>The pass that goes on now: when it began, where his foot came on the brake, and whether it can tell nothing: somebody was beside him, he left the road, or his tyres were cold.</summary>
        public double Began { get; set; } = double.NaN;
        public float Braked { get; set; }
        public bool Spoiled { get; set; }
        public int Corner => Loss.Corner.Corner.Number;
        public bool IsTold => !double.IsNegativeInfinity(SaidAt);
    }

    private Open? _tip;
    /// <summary>The lap on which he was done with each corner.</summary>
    private readonly int[] _done = new int[64];
    private LapRecord? _ended;
    private double _endedAt;
    private float _best;
    private bool _bestWasWet, _isRace, _isQualifying;
    /// <summary>What was better, when there was no room behind the corner to say it: then he hears it with the time of the lap.</summary>
    private LapTalk? _unsaid;
    /// <summary>The laps on which he has heard of the lap, of a place, of a best lap, and of the leaders.</summary>
    private int _turn, _toldLap, _toldPlace, _toldBest, _toldLeaders;
    /// <summary>The places where he loses most to the leaders: those he heard of last, and those he is to hear of now.</summary>
    private IReadOnlyList<(Place Where, float Lost)> _toldPlaces = [], _places = [];

    /// <summary>Whoever does not want to hear the time of every lap still hears where he loses it: that is a kind of its own.</summary>
    public const string LapTimes = "lap-times";
    public bool TellsTimes { get; set; } = true;
    public override string KindOf(Remark remark) => remark.Call == LapAlone ? LapTimes : Kind;

    public override double Every => 0;
    public override bool Counts => false;
    public override bool AnyWords => false;
    public override bool InGarage => _isQualifying;
    /// <summary>What is said at which level is decided here: whoever wants to hear little hears one line after his best laps.</summary>
    public override TalkLevel From(int urgency) => TalkLevel.Quiet;

    public override void Reset()
    {
        Array.Fill(_done, -SameCornerAfter);
        (_tip, _ended, _unsaid, _best, _bestWasWet, _isRace, _isQualifying, _turn) = (null, null, null, float.NaN, false, false, false, 0);
        (_toldLap, _toldPlace, _toldBest, _toldLeaders, _toldPlaces, _places) = (0, -LapsBetweenInRace, 0, -LeadersAgain, [], []);
    }

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Kind != RaceEventKind.LapCompleted || happened.Car != race.Me || race.Laps[race.Me].All is not [.., var lap]) return;
        (_ended, _endedAt) = (lap, race.Now);
        (_isRace, _isQualifying) = (race.Session.IsRace, race.Session.Kind == SessionKind.Qualifying);
    }

    public override void Look(RaceState race)
    {
        if (race.Me < 0 || race.Session.Neutralised || (race.Session.IsRace && (!IsRacing(race) || race.Pits[race.Me].InLane)))
        {
            Drop();
            (_ended, _tip, _unsaid) = (null, null, null);
            return;
        }
        if (Level == TalkLevel.Quiet) _tip = null;
        if (_tip is { } tip && race.Frame.Player.Driving) Follow(race, tip);
        // The comparison comes a moment after the time of the lap. Of a lap that nothing can be compared with there is none.
        if (_ended is not { } lap || (race.Target.Newest.Lap != lap.Number && race.Now - _endedAt < Patience)) return;
        _ended = null;
        AfterTheLine(race, lap);
    }

    // ---- after the line ----

    private void AfterTheLine(RaceState race, in LapRecord lap)
    {
        const LapMarks noLap = LapMarks.In | LapMarks.Out | LapMarks.Neutralised | LapMarks.First | LapMarks.Incomplete | LapMarks.Refuelled;
        // In practice rolling home is no lap to speak of.
        if ((lap.Marks & (_isRace ? noLap : noLap | LapMarks.Slow)) != 0 || !(lap.Time > 0)) return;
        var isWet = lap.Wetness >= WeatherSample.WetFrom || TyreMark.KindOf(lap.Tyre) == TyreKind.Wet;
        // The best lap in the dry is no measure in the rain.
        if (isWet != _bestWasWet) (_best, _bestWasWet) = (float.NaN, isWet);
        var (off, counts, number) = (lap.Time - _best, (lap.Marks & LapMarks.Invalid) == 0, LapOf(race));
        var isBest = counts && !(off >= 0);
        if (isBest) _best = lap.Time;
        var corners = race.Target.Newest.Lap == lap.Number ? race.Target.Newest.Corners : [];
        var goesOn = StaysOpen(race, corners, number);
        if (!goesOn) _tip = null;
        var (news, isNews) = (_unsaid, Math.Max(News, LapTime(race) / 2));
        _unsaid = null;
        var talk = new LapTalk
        {
            Time = TellsTimes ? lap.Time : float.NaN, Off = counts || off >= 0 ? off : float.NaN, Counts = counts,
            OfClass = isBest && race.Info.Driver(race.Me) is { } me && race.Standings.Mine is { Count: > 1 } && lap.Time <= race.Laps.ClassBest(me.ClassId) + 0.001f, Turn = _turn++,
        };
        if (_isQualifying)
        {
            // Somebody else tells him place and time.
            if (Level != TalkLevel.Quiet && Choose(race, corners, number) is { } slow) Tell(race, PlaceAlone, UntilHeSlows, At(race, slow, talk with { Time = float.NaN }));
            return;
        }
        if (Level == TalkLevel.Quiet)
        {
            if (isBest && !_isRace) Tell(race, LapAlone, isNews, talk);
            return;
        }
        if (_isRace && race.Finish.LapsTotal is > 0 and var last && number >= last - 1) return;
        // On a short lap he has half as much to say: every second time, and in between the place alone.
        if (LapTime(race) < HalfLap && number - _toldLap < 2) return;
        // In a race he is not taught on every lap, and what they work on goes on at its place without a word here.
        var teaches = !_isRace || (!goesOn && (Level == TalkLevel.Talkative || number - _toldPlace >= LapsBetweenInRace));
        var loss = !teaches ? null : goesOn ? _tip!.Loss : Choose(race, corners, number);
        if (loss is { IsSlip: false } && !goesOn) _tip = Begin(race, loss);
        if (loss is { IsSlip: true } && !goesOn) Tell(race, LapAndPlace, isNews, At(race, loss, talk));
        // One place at a time: when he still has to hear what was better there, the next one waits until he gets to it.
        else if (news is not null) Tell(race, LapAndNews, isNews, talk with { Loss = news.Loss, Place = news.Place, Gained = news.Gained });
        else if (loss is not null) TellOf(race, _tip!, talk, isNews);
        // Whoever always does the same has nothing of his own to be measured against. Then the quickest of his class are the measure.
        else if (teaches && WorstToTheLeaders(race, number) is var worst && worst.HasName()) Tell(race, _isRace ? ToTheLeaders : LapAndLeaders, _isRace ? LapTime(race) : isNews, talk, worst);
        // In a race the time alone is worth a word only after a best lap, or when he has heard nothing for long.
        else if (TellsTimes && (!_isRace || (isBest && number - _toldBest >= BestLapsBetween) || IsTooQuiet(race))) Tell(race, LapAlone, isNews, talk);
    }

    /// <summary>The lap and the place. What he has to do there is said before he is there again: then the reminder takes its place. A corner right behind the line comes too soon for that.</summary>
    private void TellOf(RaceState race, Open tip, LapTalk talk, double isNews)
    {
        var to = SecondsTo(race, tip.Brakes);
        if (to < TooSoon && tip.IsTold)
        {
            if (TellsTimes) Tell(race, LapAlone, isNews, talk);
            return;
        }
        if (to < TooSoon) (tip.IsReminded, to) = (true, to + LapTime(race) - SayItThere);
        tip.IsReminded |= LapTime(race) < HalfLap;
        // What to do there he hears right before it, when there is a calm place on the way.
        var later = tip.IsTold && !tip.IsReminded && CanBeDone(tip.Loss) && to > RemindFrom && !float.IsNaN(race.Track.LastQuiet(tip.Brakes, ShortWord).StartsIn);
        Tell(race, LapAndPlace, to, talk with { Loss = tip.Loss, Place = tip.Place, Again = tip.IsTold, Later = later });
    }

    private void Tell(RaceState race, string call, double lasts, LapTalk talk, Place place = default, float before = float.NaN) => Want(race, call, lasts, new(-1, place, Lap: talk), tries: true, before: before);

    private static LapTalk At(RaceState race, TargetLoss loss, LapTalk talk) => talk with { Loss = loss, Place = race.Track.PlaceOfCorner(loss.Corner.Corner.Number) };

    /// <summary>He was told of it and it still costs him the same: another try, unless there were enough, or another place costs clearly more.</summary>
    private bool StaysOpen(RaceState race, IReadOnlyList<TargetLoss> corners, int lap)
    {
        if (_tip is not { } tip) return false;
        var now = default(TargetLoss);
        // The corners may have been counted anew.
        foreach (var loss in corners)
            if (loss.Corner.Corner.Number == tip.Corner && LapPlace.Apart(loss.Corner.Corner.BrakingStart, tip.Brakes) <= SamePlace) now = loss;
        // Behind another car, or on a lap that says nothing, nobody can tell: it stays as it was.
        if (now is null || now.Spoiled) return tip.Tried < Tries;
        if (now.Now < WorthTelling || tip.Tried >= (_isRace && Level != TalkLevel.Talkative ? TriesInRace : Tries))
        {
            _done[tip.Corner] = lap;
            return false;
        }
        if (Choose(race, corners, lap) is { IsSlip: false } other && other.Corner.Corner.Number != tip.Corner && WorthOf(other) > (1.5f * WorthOf(now)) + ClearlyMore) return false;
        tip.Loss = now;
        return true;
    }

    /// <summary>The corner that is worth a word: it has cost him on this lap, and it does so lately. A slip only when it explains the lap, and in a race never: he knows.</summary>
    private TargetLoss? Choose(RaceState race, IReadOnlyList<TargetLoss> corners, int lap)
    {
        TargetLoss? most = null;
        foreach (var loss in corners)
        {
            var number = loss.Corner.Corner.Number;
            if ((uint)number >= (uint)_done.Length || lap - _done[number] < SameCornerAfter || !race.Track.PlaceOfCorner(number).HasName() || (_isRace && loss.IsSlip)) continue;
            if (WorthOf(loss) >= (loss.IsSlip ? Slip : WorthTelling) && loss.Now < Accident && !(WorthOf(loss) <= (most is null ? 0 : WorthOf(most)))) most = loss;
        }
        return most;
    }

    /// <summary>Seconds that he can count on. Without a reason there is less that he can do about it.</summary>
    private static float WorthOf(TargetLoss loss) => loss.IsSlip ? loss.Now : Math.Min(loss.Now, loss.Corner.Worth) * (CanBeDone(loss) ? 1 : 0.7f);

    /// <summary>He can do something about it. Speed on the straight may be the wind, or a car that he had in front of him that time; and nobody brakes better who is told to brake less.</summary>
    private static bool CanBeDone(TargetLoss loss) => !loss.IsSlip && loss.Corner.Cause is not (TargetCause.None or TargetCause.SpeedOnTheStraight or TargetCause.BrakesLess);

    private static Open Begin(RaceState race, TargetLoss loss)
    {
        var (corner, piece) = (loss.Corner.Corner, loss.Corner);
        var behind = LapPlace.Within(corner.Exit + (BehindIt / race.Track.Length));
        var end = LapPlace.Ahead(piece.From, behind) < LapPlace.Ahead(piece.From, piece.Until) ? behind : piece.Until;
        return new Open(loss, race.Track.PlaceOfCorner(corner.Number), piece.From, end, corner.BrakingStart);
    }

    // ---- at the place ----

    private void Follow(RaceState race, Open tip)
    {
        const TrackFlags danger = TrackFlags.Yellow | TrackFlags.Caution | TrackFlags.Red;
        // On cold tyres, under a yellow flag and beside another car nobody is told to brake later.
        var isCalm = (race.Frame.Flags & danger) == 0 && race.Frame.Player.Beside is SideBySide.Clear or SideBySide.Unknown && !IsBetweenStints(race);
        if (!tip.IsReminded && isCalm && CanBeDone(tip.Loss) && race.Now - tip.SaidAt > JustSaid && double.IsNaN(tip.Began) && Waits is not { Fate: Fate.Speaks }
            && SecondsTo(race, tip.Brakes) is > 2 and var seconds && seconds < (Waits is null ? RemindFrom : SayItThere))
        {
            tip.IsReminded = true;
            Tell(race, Reminder, seconds - 1, Of(tip), before: tip.Brakes);
        }
        // So late there is no reminder any more: then he hears what to do with the lap.
        if (Waits is { Call: LapAndPlace, Fate: Fate.Waits, Subject.Lap: { Later: true } talk } && SecondsTo(race, tip.Brakes) is < RemindFrom and var left) Tell(race, LapAndPlace, left, talk with { Later = false });
        if (race.Passed(race.Me, tip.From, out var at)) (tip.Began, tip.Braked, tip.Spoiled) = (at, float.NaN, false);
        if (double.IsNaN(tip.Began)) return;
        ref readonly var car = ref race.Frame.PlayerCar;
        if (float.IsNaN(tip.Braked) && race.Frame.Player.Brake > 0.05f) tip.Braked = car.LapFraction;
        tip.Spoiled |= !isCalm || car.Spot == TrackSpot.OffTrack;
        if (!race.Passed(race.Me, tip.End, out var ended)) return;
        var took = (float)(ended - tip.Began);
        (tip.Began, tip.IsReminded) = (double.NaN, false);
        // Whoever has not heard of it yet has tried nothing.
        if (tip.Spoiled || !tip.IsTold) return;
        tip.Tried++;
        AfterThePlace(race, tip, took);
    }

    /// <summary>Was it better? By the clock from before the braking to behind the corner, and only when he is not slower there now.</summary>
    private void AfterThePlace(RaceState race, Open tip, float took)
    {
        const float slower = 0.7f, sameBrake = 3;
        var (loss, player) = (tip.Loss, race.Frame.Player);
        var before = loss.Corner.Mine ?? loss.Newest;
        // The better one of what he did last and of what he usually does: so nothing is praised that was only less bad.
        var gained = Math.Min(loss.Newest.SecondsBetween(tip.From, tip.End), before.SecondsBetween(tip.From, tip.End)) - took;
        var left = took - loss.Against.SecondsBetween(tip.From, tip.End);
        var isSlower = before.SpeedAt(tip.End) - player.Speed > slower;
        // Metres that he braked later than before, and later than on the lap he is compared with.
        var asked = loss.Corner.Cause == TargetCause.BrakesLater;
        var later = asked ? (LapPlace.Way(tip.Brakes, tip.Braked) - LapPlace.Way(tip.Brakes, BrakesOn(before, tip))) * race.Track.Length : float.NaN;
        if (gained >= Felt && !isSlower)
        {
            var isDone = left < Worked;
            if (isDone) _done[tip.Corner] = LapOf(race);
            Tell(race, Better, RightAfter, Of(tip, gained, isDone || left < WorthTelling ? float.NaN : left));
            if (isDone) _tip = null;
            return;
        }
        if (asked && later > loss.Corner.BrakesLater + sameBrake && (gained < -Felt || isSlower)) Tell(race, TooMuch, RightAfter, Of(tip));
        else if (MathF.Abs(gained) < Felt && CanBeDone(loss) && !(later >= sameBrake) && !(_isRace && Level != TalkLevel.Talkative)) Tell(race, Same, RightAfter, Of(tip));
    }

    /// <summary>Where the brake came on in this corner on a lap that is kept.</summary>
    private static float BrakesOn(TargetLap lap, Open tip)
    {
        var step = (int)(tip.From * lap.Steps);
        for (var i = 0; i < lap.Steps / 4; i++)
            if (lap.Brake[(step + i) % lap.Steps] >= TargetBraking.On) return (step + i) % lap.Steps / (float)lap.Steps;
        return float.NaN;
    }

    private LapTalk Of(Open tip, float gained = float.NaN, float left = float.NaN) => new() { Loss = tip.Loss, Place = tip.Place, Again = true, Gained = gained, Left = left, Turn = _turn++ };

    // ---- against the others ----

    /// <summary>Where he loses most to the leaders of his class, from the times of all cars: so also where the game tells nothing of his pedals. No place when there is none, or he has heard of it.</summary>
    private Place WorstToTheLeaders(RaceState race, int lap)
    {
        // Of two that cost him about the same now one is the worst and now the other.
        if (Blocks.LostToTheLeaders(race) is not [var worst, ..] places || places.Sum(place => place.Lost) < WorthTellingInAll || !places.All(place => place.Where.HasName())
            || (lap - _toldLeaders < LeadersAgain && _toldPlaces.Any(told => IsSame(told.Where, worst.Where)))) return default;
        // They have just worked on it.
        foreach (var corner in race.Track.Corners)
            if ((uint)corner.Number < (uint)_done.Length && lap - _done[corner.Number] < SameCornerAfter && IsSame(race.Track.PlaceOfCorner(corner.Number), worst.Where)) return default;
        _places = places;
        return worst.Where;
    }

    /// <summary>One twentieth of the lap can be the end of a straight on this lap and the corner on the next.</summary>
    private static bool IsSame(Place one, Place other) => LapPlace.Apart(one.Fraction, other.Fraction) <= SamePlace || one with { Fraction = 0 } == other with { Fraction = 0 };

    // ---- what has become of it ----

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark is { Call: Better, Fate: Fate.HeldBack }) _unsaid = remark.Subject.Lap;
        if (remark.Fate != Fate.Said) return;
        var (call, number) = (remark.Call, LapOf(race));
        if (call is LapAndPlace or Reminder && _tip is { } tip) tip.SaidAt = race.Now;
        if (call is LapAndPlace or ToTheLeaders) _toldPlace = number;
        if (call is ToTheLeaders or LapAndLeaders) (_toldLeaders, _toldPlaces) = (number, _places);
        if (call is not (LapAlone or LapAndPlace or LapAndNews or LapAndLeaders)) return;
        _toldLap = number;
        if (remark.Subject.Lap is { Off: < 0 }) _toldBest = number;
    }

    /// <summary>"Not this again" means this corner, not all of his help.</summary>
    public override bool Forget(Remark remark)
    {
        if (remark.Subject.Lap is not { Loss.Corner.Corner.Number: var corner }) return false;
        _done[corner] = int.MaxValue / 2;
        if (_tip?.Corner == corner) _tip = null;
        return true;
    }
}
