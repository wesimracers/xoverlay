using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Talk;

/// <summary>
/// A lap is a conversation. After the line he says what the lap was and which one place has cost most, with the reason; shortly before that place he reminds of it, and behind
/// it he says whether it has worked. He stays with one place until it has worked, for three tries, or until another one costs clearly more; and when a driver gets it right
/// later, he has not forgotten. In a race he begins with a place only every third lap, tries it twice, and measures against the leaders of the class too.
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
    /// Seconds in one corner: what is worth a word, on this lap and lately, and in one that has no name and takes more of his thoughts; a slip; what is no way to take a corner any more but an accident, and he knows of it;
    /// what another place has to cost more before he changes to it; what a driver can feel, and what is more than he differs from lap to lap; and what is left of it when it has worked.
    /// </summary>
    private const float WorthTelling = 0.1f, WithoutName = 0.2f, Slip = 0.3f, Accident = 2, ClearlyMore = 0.1f, Felt = 0.05f, ClearlyFelt = 0.15f, Worked = 0.08f;
    /// <summary>Metres per second that he is slower on the way out of the corner: then the time is not found, only moved.</summary>
    private const float Slower = 0.7f;
    /// <summary>The share of a slow lap that one slip must have cost. And a lap that is so many seconds slower was one in traffic: in a race its time says nothing.</summary>
    private const float Explains = 0.4f, InTraffic = 1;
    /// <summary>Laps of silence after which he says at least how the lap was: what was said last was said behind the line too.</summary>
    private const float AlmostALap = 0.75f;
    /// <summary>To the leaders of the class: a lap in both places together, and how near two places are one, as a share of the lap.</summary>
    private const float WorthTellingInAll = 0.2f, SamePlace = 0.04f;
    private const int Tries = 3, SameCornerAfter = 6, LeadersAgain = 12;
    /// <summary>In a race, where every lap is a little quicker while the tank gets empty, a best lap is news only now and then.</summary>
    private const int TriesInRace = 2, LapsBetweenInRace = 3, BestLapsBetween = 5, LapsAloneInRace = 2;
    /// <summary>Seconds. The comparison needs a moment after the line; the time of a lap is news for so long at least, in qualifying until he slows down; and right after he has spoken of a place he reminds of nothing.</summary>
    private const double Patience = 1.5, News = 35, UntilHeSlows = 1500, JustSaid = 8;
    /// <summary>
    /// Seconds before the place: from there on the voice can make the reminder ready; what has not been said by then is said there; and when it comes sooner than that behind
    /// the line, he is through there before he hears of the lap. Behind the place the driver knows for so long what is meant.
    /// </summary>
    private const float RemindFrom = 25, FarthestReminder = 35, SayItThere = 7, TooSoon = 9, RightAfter = 9;
    /// <summary>Seconds that a reminder takes with the breath before it, and one that also says "after this one". And metres behind the corner where its time is taken: he is on the straight, and it is still about this corner.</summary>
    private const float ShortWord = 3.3f, LongerWord = 4.2f, BehindIt = 60;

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
        /// <summary>When he has heard of it last, and on which lap he was told how it went.</summary>
        public double SaidAt { get; set; } = double.NegativeInfinity;
        public int JudgedOn { get; set; } = -2;
        public bool IsReminded { get; set; }
        /// <summary>The pass that goes on now: when it began, where his foot came on the brake, and whether it can tell nothing: somebody was beside him, he left the road, or his tyres were cold.</summary>
        public double Began { get; set; } = double.NaN;
        public float Braked { get; set; }
        public bool Spoiled { get; set; }
        /// <summary>He has asked too much of the car there just now: this is no moment to ask for more.</summary>
        public bool WasTooMuch { get; set; }
        public int Corner => Loss.Corner.Corner.Number;
        public bool IsTold => !double.IsNegativeInfinity(SaidAt);

        /// <summary>The corners may have been counted anew.</summary>
        public bool IsAt(TargetLoss loss) => loss.Corner.Corner.Number == Corner && LapPlace.Apart(loss.Corner.Corner.BrakingStart, brakes) <= SamePlace;
    }

    /// <summary>What there is to say of a lap.</summary>
    /// <param name="Teaches">It is the turn of a place.</param>
    private sealed record Words(LapTalk Talk, int Lap, bool IsBest, bool Teaches, TargetLoss? Loss);

    private Open? _tip;
    /// <summary>What he has left alone after some tries without success.</summary>
    private Open? _left;
    /// <summary>What still has to be said of the lap, and what he has tried to say of it without having been heard.</summary>
    private Words? _words, _last;
    /// <summary>The lap on which he was done with each corner, and how often he has left it alone without success: every time he tries it once less, and others come before it.</summary>
    private readonly int[] _done = new int[64], _failed = new int[64];
    private LapRecord? _ended;
    private double _endedAt;
    /// <summary>His best lap, and the last one whose time he has heard as a number, NaN when it was not the last one he heard of.</summary>
    private float _best, _toldTime;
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
        Array.Clear(_failed);
        (_tip, _left, _words, _last, _ended, _unsaid, _best, _toldTime, _bestWasWet, _isRace, _isQualifying, _turn) = (null, null, null, null, null, null, float.NaN, float.NaN, false, false, false, 0);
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
            (_ended, _words, _last, _tip, _left, _unsaid) = (null, null, null, null, null, null);
            return;
        }
        if (Level == TalkLevel.Quiet) _tip = null;
        if (_tip is { } tip && race.Frame.Player.Driving) Follow(race, tip);
        // The comparison comes a moment after the time of the lap. Of a lap that nothing can be compared with there is none.
        if (_ended is { } lap && (race.Target.Newest.Lap == lap.Number || race.Now - _endedAt >= Patience))
        {
            _ended = null;
            AfterTheLine(race, lap);
        }
        if (_words is not { } words || ComesFirst(race)) return;
        (_words, _last) = (null, words);
        if (race.Now - _endedAt < News) SayTheLap(race, words);
    }

    /// <summary>
    /// The place comes so soon behind the line that he is through there before he could do anything with words about it, or he has just been there: how it went comes first.
    /// Then nobody tells him what he has just done right.
    /// </summary>
    private bool ComesFirst(RaceState race) =>
        (_tip is { } tip && (!double.IsNaN(tip.Began) || SecondsTo(race, tip.Brakes) < TooSoon)) || Waits is { Call: Better or Same or TooMuch, Fate: Fate.Waits or Fate.Speaks };

    // ---- after the line ----

    /// <summary>What the lap was, and what of it is worth a word.</summary>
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
        LookBack(corners, number);
        var talk = new LapTalk
        {
            // In a race every lap counts, whatever the game thinks of its time.
            Time = TellsTimes && (counts || !_isRace) ? lap.Time : float.NaN, Off = counts || off >= 0 ? off : float.NaN, Since = _toldLap == number - 1 ? lap.Time - _toldTime : float.NaN, Counts = counts,
            OfClass = isBest && race.Info.Driver(race.Me) is { } me && race.Standings.Mine is { Count: > 1 } && lap.Time <= race.Laps.ClassBest(me.ClassId) + 0.001f, Turn = _turn++,
        };
        if (_isQualifying)
        {
            // Somebody else tells him place and time.
            if (Level != TalkLevel.Quiet && (SlipOf(race, corners, number, off) ?? Choose(race, corners, number)) is { } slow) Tell(race, PlaceAlone, UntilHeSlows, At(race, slow, talk with { Time = float.NaN }));
            return;
        }
        if (Level == TalkLevel.Quiet)
        {
            if (isBest && !_isRace) Tell(race, LapAlone, Math.Max(News, LapTime(race) / 2), talk);
            return;
        }
        if (Moment.Ends(race)) return;
        // On a short lap he has half as much to say: every second time, and in between the place alone.
        if (LapTime(race) < HalfLap && number - _toldLap < 2) return;
        // In a race he is not taught on every lap, and what they work on goes on at its place without a word here.
        var teaches = !_isRace || (!goesOn && (Level == TalkLevel.Talkative || number - _toldPlace >= LapsBetweenInRace));
        var loss = !teaches ? null : SlipOf(race, corners, number, off) ?? (goesOn ? _tip!.Loss : Choose(race, corners, number));
        if (loss is { IsSlip: false } && !goesOn) _tip = Begin(race, loss);
        _words = new Words(talk, number, isBest, teaches, loss);
    }

    private void SayTheLap(RaceState race, Words words)
    {
        var (talk, number, isBest, teaches, loss) = words;
        var (news, isNews) = (_unsaid, Math.Max(News, LapTime(race) / 2));
        _unsaid = null;
        // What went wrong once is old news when he is there again.
        if (loss is { IsSlip: true }) Tell(race, LapAndPlace, Math.Min(isNews, SecondsTo(race, loss.Corner.Corner.BrakingStart)), At(race, loss, talk));
        // One place at a time: when he still has to hear what was better there, the next one waits until he gets to it.
        else if (news is not null) Tell(race, LapAndNews, isNews, talk with { Loss = news.Loss, Place = news.Place, Gained = news.Gained });
        // How it went there he has just heard, and what to do he hears right before it. After a best lap that comes first, and a place where he can do nothing has time.
        // One without a name he hears of only when he gets to it.
        else if (loss is not null && (!isBest || CanBeDone(loss)) && _tip is { WasTooMuch: false } tip && tip.Place.HasName() && tip.JudgedOn < number - 1) TellOf(race, tip, talk);
        // Whoever always does the same has nothing of his own to be measured against. Then the quickest of his class are the measure.
        else if (teaches && loss is null && WorstToTheLeaders(race, number) is var worst && worst.HasName()) Tell(race, _isRace ? ToTheLeaders : LapAndLeaders, _isRace ? LapTime(race) : isNews, talk, worst);
        // In a race the time alone is worth a word only after a best lap, or on every other one on which nobody has said anything else: except for somebody who wants to hear all he has.
        else if (talk.Time > 0 && (!_isRace || (isBest && number - _toldBest >= BestLapsBetween) || (IsWorthIt() && !(talk.Off > InTraffic)))) Tell(race, LapAlone, isNews, talk);

        bool IsWorthIt() => Level == TalkLevel.Talkative || (number - _toldLap >= LapsAloneInRace && IsTooQuiet(race, AlmostALap));
    }

    /// <summary>The lap and the place. What he has to do there is said before he is there again: then the reminder takes its place.</summary>
    private void TellOf(RaceState race, Open tip, LapTalk talk)
    {
        var to = SecondsTo(race, tip.Brakes);
        // What to do there he hears right before it, when there is a calm place on the way.
        var later = tip.IsTold && Reminds(race, tip) && to > RemindFrom && !float.IsNaN(RemindAt(race, tip.Loss.Corner.Corner).Before);
        Tell(race, LapAndPlace, to, talk with { Loss = tip.Loss, Place = tip.Place, Again = tip.IsTold, Later = later });
    }

    private void Tell(RaceState race, string call, double lasts, LapTalk talk, Place place = default, float before = float.NaN) => Want(race, call, lasts, new(-1, place, Lap: talk), tries: true, before: before);

    private static LapTalk At(RaceState race, TargetLoss loss, LapTalk talk) => talk with { Loss = loss, Place = race.Track.PlaceOfCorner(loss.Corner.Corner.Number) };

    /// <summary>He was told of it and it still costs him the same: another try, unless there were enough, or another place costs clearly more.</summary>
    private bool StaysOpen(RaceState race, IReadOnlyList<TargetLoss> corners, int lap)
    {
        if (_tip is not { } tip) return false;
        var now = corners.FirstOrDefault(tip.IsAt);
        // Behind another car, or on a lap that says nothing, nobody can tell: it stays as it was.
        if (now is null || now.Spoiled) return tip.Tried < Tries;
        if (now.Now < WorthTelling || IsSlippery(race, now.Corner) || tip.Tried >= Math.Max(1, (_isRace && Level != TalkLevel.Talkative ? TriesInRace : Tries) - _failed[tip.Corner]))
        {
            _done[tip.Corner] = lap;
            if (now.Now < WorthTelling || !tip.IsTold) return false;
            _failed[tip.Corner]++;
            _left = tip;
            return false;
        }
        if (Choose(race, corners, lap) is { } other && !tip.IsAt(other) && WorthOf(other) > (1.5f * WorthOf(now)) + ClearlyMore) return false;
        tip.Loss = now;
        return true;
    }

    /// <summary>After some tries he has left it alone, and now it works: that the driver wants to hear.</summary>
    private void LookBack(IReadOnlyList<TargetLoss> corners, int lap)
    {
        if (_left is not { } left) return;
        if (corners.FirstOrDefault(left.IsAt) is { Spoiled: false } now && now.Now < Worked && left.Loss.Now - now.Now is >= WorthTelling and var gained)
            (_unsaid, _left) = (new LapTalk { Loss = left.Loss, Place = left.Place, Again = true, Gained = gained }, null);
        else if (lap - _done[left.Corner] >= SameCornerAfter) _left = null;
    }

    /// <summary>The corner that is worth a word: it has cost him on this lap, and it does so lately.</summary>
    private TargetLoss? Choose(RaceState race, IReadOnlyList<TargetLoss> corners, int lap)
    {
        var (most, worth) = ((TargetLoss?)null, 0f);
        foreach (var loss in corners)
        {
            if (loss.IsSlip || lap - DoneOn(loss) < SameCornerAfter || !(WorthOf(loss) >= WorthTelling) || !CanBeTold(race, loss)) continue;
            // What he loses in the second half of a chicane he has brought along from the first one.
            if (_left is { } left && LapPlace.Apart(loss.Corner.Corner.BrakingStart, left.Brakes) <= SamePlace) continue;
            var here = WorthOf(loss) / (1 + _failed[loss.Corner.Corner.Number]);
            if (here > worth) (most, worth) = (loss, here);
        }
        return most;
    }

    /// <summary>What went wrong once, where it explains the lap: it has cost more than any other corner and a good part of what the lap has lost. In a race he knows it himself.</summary>
    private TargetLoss? SlipOf(RaceState race, IReadOnlyList<TargetLoss> corners, int lap, float off) =>
        !_isRace && corners.MaxBy(loss => loss.Now) is { IsSlip: true, Now: >= Slip } most && !(most.Now < Explains * off) && DoneOn(most) <= lap && CanBeTold(race, most) ? most : null;

    /// <summary>
    /// A corner that has no name can only be spoken of right before it, "next corner": so there has to be something to do, and calm on the way there. And it must be certain that the
    /// time was lost in this one.
    /// </summary>
    private static bool CanBeTold(RaceState race, TargetLoss loss) => loss.Now < Accident && !IsSlippery(race, loss.Corner)
        && (race.Track.PlaceOfCorner(loss.Corner.Corner.Number).HasName() || (race.Track.KnowsMost() && CanBeDone(loss) && WorthOf(loss) >= WithoutName && LapTime(race) >= HalfLap && !float.IsNaN(RemindAt(race, loss.Corner.Corner).Before)));

    /// <summary>The lap on which he was done with this corner. Above all laps when he does not want to hear of it.</summary>
    private int DoneOn(TargetLoss loss) => (uint)loss.Corner.Corner.Number < (uint)_done.Length ? _done[loss.Corner.Corner.Number] : int.MaxValue / 2;

    /// <summary>Everybody is slower there now, or everywhere because it gets wetter: that is the road and not he, and nobody shall ask him for more on it.</summary>
    private static bool IsSlippery(RaceState race, TargetCorner corner)
    {
        if (race.Weather.Track == TrackTrend.GettingWetter) return true;
        foreach (ref readonly var stretch in race.Field.Slippery)
            if (LapPlace.Ahead(corner.From, stretch.From) < LapPlace.Ahead(corner.From, corner.Until) || LapPlace.Ahead(stretch.From, corner.From) < LapPlace.Ahead(stretch.From, stretch.To)) return true;
        return false;
    }

    /// <summary>Seconds that he can count on. Without a reason there is less that he can do about it.</summary>
    private static float WorthOf(TargetLoss loss) => Math.Min(loss.Now, loss.Corner.Worth) * (CanBeDone(loss) ? 1 : 0.7f);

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

    /// <summary>He reminds of a place where there is something to do. On short laps there is no time for it.</summary>
    private static bool Reminds(RaceState race, Open tip) => CanBeDone(tip.Loss) && LapTime(race) >= HalfLap;

    private static bool HasRoomBefore(RaceState race, float place, float seconds) => !float.IsNaN(race.Track.LastQuiet(place, seconds).StartsIn);

    /// <summary>
    /// The braking point that a reminder comes before: that of the corner itself, or where there is no calm in front of it the one of the corner before. That he has to hear too:
    /// "after this one". NaN when there is no room there either.
    /// </summary>
    private static (float Before, bool IsEarly) RemindAt(RaceState race, Corner corner)
    {
        if (HasRoomBefore(race, corner.BrakingStart, ShortWord)) return (corner.BrakingStart, false);
        Corner? before = null;
        foreach (var other in race.Track.Corners)
            if (other.Slows && other.Number != corner.Number && (before is null || LapPlace.Ahead(other.BrakingStart, corner.BrakingStart) < LapPlace.Ahead(before.BrakingStart, corner.BrakingStart))) before = other;
        return before is not null && HasRoomBefore(race, before.BrakingStart, LongerWord) ? (before.BrakingStart, true) : (float.NaN, false);
    }

    private void Follow(RaceState race, Open tip)
    {
        const TrackFlags danger = TrackFlags.Yellow | TrackFlags.Caution | TrackFlags.Red;
        // On cold tyres, under a yellow flag, on a slippery road and beside another car nobody is told to brake later.
        var isCalm = (race.Frame.Flags & danger) == 0 && race.Frame.Player.Beside is SideBySide.Clear or SideBySide.Unknown && !IsBetweenStints(race) && !IsSlippery(race, tip.Loss.Corner);
        if (!tip.IsReminded && isCalm && Reminds(race, tip) && race.Now - tip.SaidAt > JustSaid && double.IsNaN(tip.Began) && Waits is not ({ Fate: Fate.Speaks } or { Call: Reminder }) && SecondsTo(race, tip.Brakes) is < FarthestReminder and var there
            && RemindAt(race, tip.Loss.Corner.Corner) is (>= 0 and var before, var isEarly) && SecondsTo(race, before) is > 2 and var seconds && seconds <= there && seconds < (Waits is null ? RemindFrom : SayItThere))
            Tell(race, Reminder, seconds - 1, Of(tip) with { IsEarly = isEarly }, before: before);
        // So late there is no reminder any more: then he hears what to do with the lap.
        if (Waits is { Call: LapAndPlace, Fate: Fate.Waits, Subject.Lap: { Later: true } talk } && SecondsTo(race, tip.Brakes) is < RemindFrom and var left) Tell(race, LapAndPlace, left, talk with { Later = false });
        if (race.Passed(race.Me, tip.From, out var at)) (tip.Began, tip.Braked, tip.Spoiled, tip.WasTooMuch) = (at, float.NaN, false, false);
        if (double.IsNaN(tip.Began)) return;
        ref readonly var car = ref race.Frame.PlayerCar;
        if (float.IsNaN(tip.Braked) && race.Frame.Player.Brake > 0.05f) tip.Braked = car.LapFraction;
        tip.Spoiled |= !isCalm || car.Spot == TrackSpot.OffTrack;
        if (!race.Passed(race.Me, tip.End, out var ended)) return;
        var took = (float)(ended - tip.Began);
        (tip.Began, tip.IsReminded) = (double.NaN, false);
        if (tip.Spoiled) return;
        if (tip.IsTold)
        {
            tip.Tried++;
            AfterThePlace(race, tip, took);
        }
        // He has found it himself before anybody could speak of it.
        else if (HasIt(tip, took, race.Frame.Player.Speed)) _tip = null;
    }

    /// <summary>As quick as the best one through there, and out of the corner as fast: what is missing then only shows on the straight.</summary>
    private static bool HasIt(Open tip, float took, float speed) =>
        took - tip.Loss.Against.SecondsBetween(tip.From, tip.End) < Worked && tip.Loss.Against.SpeedAt(tip.End) - speed <= Slower;

    /// <summary>Was it better? By the clock from before the braking to behind the corner, and only when he is not slower there now.</summary>
    private void AfterThePlace(RaceState race, Open tip, float took)
    {
        const float sameBrake = 3;
        var (loss, player) = (tip.Loss, race.Frame.Player);
        var (usual, last) = (loss.Corner.Mine ?? loss.Newest, loss.Newest.SecondsBetween(tip.From, tip.End) - took);
        // Clearly quicker than on the pass that he was told of: "same again" would be wrong, also when he usually is so quick. Else the better one of the two counts, and after a slip
        // too: so nothing is praised that was only less bad.
        var isClear = !loss.IsSlip && last >= ClearlyFelt;
        var (before, gained) = isClear ? (loss.Newest, last) : (usual, Math.Min(last, usual.SecondsBetween(tip.From, tip.End) - took));
        var left = took - loss.Against.SecondsBetween(tip.From, tip.End);
        var isSlower = before.SpeedAt(tip.End) - player.Speed > Slower;
        // Metres that he braked later than he usually does: from there the tip has counted.
        var asked = loss.Corner.Cause == TargetCause.BrakesLater;
        var later = asked ? (LapPlace.Way(tip.Brakes, tip.Braked) - LapPlace.Way(tip.Brakes, BrakesOn(usual, tip))) * race.Track.Length : float.NaN;
        if (gained >= Felt && !isSlower)
        {
            var isDone = HasIt(tip, took, player.Speed);
            if (isDone) _done[tip.Corner] = LapOf(race);
            Tell(race, Better, RightAfter, Of(tip, gained, isDone || left < WorthTelling ? float.NaN : left));
            if (isDone) _tip = null;
            return;
        }
        if (asked && later > loss.Corner.BrakesLater + sameBrake && (gained < -Felt || isSlower))
        {
            tip.WasTooMuch = true;
            Tell(race, TooMuch, RightAfter, Of(tip));
        }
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
        var (call, number) = (remark.Call, LapOf(race));
        if (remark is { Call: Better, Fate: Fate.HeldBack }) _unsaid = remark.Subject.Lap;
        // There was no calm place on the way there: then he hears of the lap behind it.
        if (remark.Fate == Fate.HeldBack && call is LapAndPlace or Reminder && race.Now > remark.Until) _words ??= _last is { Loss.IsSlip: true } once ? once with { Loss = null, Teaches = false } : _last;
        if (call == Reminder && _tip is { } next) next.IsReminded = true;
        if (remark.Fate != Fate.Said) return;
        if (call is LapAlone or LapAndPlace or LapAndNews or LapAndLeaders) _last = null;
        // Right behind the line, where the words about the lap have waited for it: now they are old news.
        if (call == Better) _words = null;
        if (_tip is { } tip)
        {
            // Of a corner without a name he has heard with this.
            if (call is Reminder && !tip.IsTold) _toldPlace = number;
            if (call is Reminder || (call is LapAndPlace && remark.Subject.Lap is { Loss.IsSlip: false })) tip.SaidAt = race.Now;
            if (call is Better or Same or TooMuch) tip.JudgedOn = number;
            // With the lap he has heard already what to do there, and it is not far.
            tip.IsReminded |= call == LapAndPlace && remark.Subject.Lap is { Again: true, Later: false } && SecondsTo(race, tip.Brakes) < RemindFrom;
        }
        if (call is LapAndPlace or ToTheLeaders) _toldPlace = number;
        if (call is ToTheLeaders or LapAndLeaders) (_toldLeaders, _toldPlaces) = (number, _places);
        if (call is not (LapAlone or LapAndPlace or LapAndNews or LapAndLeaders)) return;
        _toldLap = number;
        _toldTime = remark.Made?.Line?.Facts.Any(static fact => fact.Path is "lap.time" or "lap.whole_time") == true ? remark.Subject.Lap!.Time : float.NaN;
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
