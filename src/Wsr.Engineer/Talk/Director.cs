using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>
/// Decides what is worth saying, and when. It watches the race after every frame, chooses a quiet moment on the track, and
/// keeps count, so that he never talks too much, never twice, and never about something that is over. It works without any AI.
/// <para>What there is to say: Notices*.cs. The moment: Moment.cs. Buttons, questions and taps: Director.Answers.cs.</para>
/// </summary>
public sealed partial class Director
{
    /// <summary>Seconds of silence after any speech, by urgency: ears need time to come back to the car. In a race a little more, and on a short oval a lap at least, for all that has time.</summary>
    private static readonly double[] Pause = [0, 0, 8, 10, 10];
    private const double PauseInPractice = 6;
    /// <summary>He may be this many calls ahead of his share: two that belong together, after a long silence.</summary>
    private const float MostCredit = 2;
    /// <summary>Seconds. A lap counts as at most so long: one lap is seven minutes on the Nordschleife.</summary>
    internal const float LongestLap = 150;
    private const int MostFaults = 3;
    /// <summary>Seconds: a place that comes so soon is worth waiting for, and nothing else is said before it.</summary>
    private const float SoonIs = 12;
    /// <summary>Seconds: longer than this he does not talk on his own while the driver drives, however long the straight is. And how much too early a word may come that belongs before a place.</summary>
    private const float Longest = 6.5f, Early = 0.5f;
    /// <summary>Seconds: with a car close by he says it in a few words.</summary>
    private const float InTraffic = 3;
    /// <summary>Seconds: three words. Nothing worth saying before a corner is shorter.</summary>
    private const float Shortest = 1.3f;
    /// <summary>Seconds: a voice that has not said it by then does not come, and what is nearly over may go on although the driver brakes.</summary>
    private const float VoiceIsLost = 6, NearlyDone = 0.6f;
    /// <summary>Seconds: "last lap" is over in a moment. When its time runs out it is said beside another car too: in a crowd there may be no better place on the whole lap.</summary>
    private const float LastChance = 4, InAMoment = 1.2f;
    /// <summary>Whoever has heard this share of a sentence knows the rest.</summary>
    private const float MostlyHeard = 0.7f;
    /// <summary>Seconds: two reasons for the same sentence within this time are one.</summary>
    private const double Twice = 60;
    /// <summary>What he can say while the crew works, beyond his share.</summary>
    private const int MostInBox = 3;
    private const double PauseInBox = 1.5;

    private readonly IVoiceLine _line;
    private readonly IPitDesk _pits;
    private readonly Func<AppSettings> _settings;
    private readonly Notice[] _notices;
    private readonly StopNotice _stops = new();
    private readonly WeatherNotice _weather = new();
    private readonly TipNotice _tips = new();
    private readonly GapNotice _gaps = new();
    private readonly PlaceNotice _place = new();
    private readonly GarageNotice _garage = new();
    private readonly PitCardNotice _card;
    /// <summary>The talk about the setup, and about the race that is over. Null when nobody keeps the setups.</summary>
    private readonly GarageDesk? _desk;
    private readonly Moment _moment = new();
    private RaceState? _race;
    private int _epoch = -1;
    private long _event;
    private double _now, _nextVerdict;

    private Phrases? _phrases;
    private SpeakingTime _time = new(Language.English);
    private (Language Language, Character Character, int Epoch) _words = (Language.English, Character.CalmPro, -1);

    /// <summary>What is being said, and for whom: nobody when it is an answer.</summary>
    private Call? _call;
    private Notice? _for;
    private Remark? _remark;
    /// <summary>What the voice was asked to make ready, and what "say again" would say: the last thing he has heard, if only in part.</summary>
    private Call? _prepared, _again;
    private Spoken? _last;
    private double _saidAt, _silentSince = double.NegativeInfinity, _creditAt, _began;
    /// <summary>Calls he may make, and seconds from the decision to the first sound.</summary>
    private float _credit = 1, _lead = 0.3f;
    private int _toldInBox;
    /// <summary>Why he has stopped himself, null when he has not.</summary>
    private string? _stopped;

    /// <param name="desk">Setup work and the talk after a race. Belongs to this director alone.</param>
    public Director(IVoiceLine line, IPitDesk pits, Func<AppSettings> settings, GarageDesk? desk = null)
    {
        (_line, _pits, _settings, _desk) = (line, pits, settings, desk);
        _card = new PitCardNotice(pits, (call, race) => Facts(call, race, Rules(_settings()), new CallSubject(-1)), () => IsAskedAboutStop);
        _notices =
        [
            _stops, new PitWorkNotice(), new BoxNotice(), _card, new FlagNotice(), new PenaltyNotice(), new FlatTyreNotice(), new OrderNotice(), new FuelNotice(), new AfterStopNotice(),
            new RuleNotice(), new FightNotice(), new RivalNotice(), new GripNotice(), new TyreNotice(), _weather, new TrafficNotice(), new GoalNotice(), new DoorNotice(), new SavingNotice(), new PointsNotice(),
            new DamageNotice(), new SwitchNotice(), new PaceNotice(), new CheckNotice(), _place, new SprintNotice(), new TrapNotice(), new SunNotice(), new WindNotice(), _tips, _gaps, new LastRaceNotice(), new PraiseNotice(), .. desk?.Notices ?? [], _garage,
        ];
        foreach (var notice in _notices) notice.Log = Calls;
    }

    /// <summary>Everything he has said or held back in this session.</summary>
    public CallLog Calls { get; } = new();

    /// <summary>The car he speaks of right now.</summary>
    public PointedCar Pointed { get; private set; } = PointedCar.None;

    /// <summary>The driver has said in two sessions that he does not want to hear of this kind: it belongs into <see cref="EngineerSettings.SilentKinds"/>. On the race thread.</summary>
    public event Action<string>? SwitchedOff;

    /// <summary>Somebody can hear and understand free speech: then he may ask the driver to read something aloud.</summary>
    public bool CanThink { get => _weather.CanListen; set => _weather.CanListen = _garage.CanListen = value; }

    /// <summary>
    /// No service gets to know what he says: no brain that reads the story of the evening, and no voice but that of Windows. Only then
    /// he may speak of a bought setup that the driver has not opened for the AI.
    /// </summary>
    public bool StaysHere { get; set; }

    /// <summary>What he says at this moment cannot wait: nothing else may sound now. On the race thread.</summary>
    public bool SaysUrgent => _remark is { Urgency: 0 };

    /// <summary>Which setup may be spoken of, see <see cref="PictureRules"/>.</summary>
    public Core.Setup.ISetupShelf? Shelf { get; init; }

    /// <summary>Where the facts come from.</summary>
    internal Func<string, RaceState, PictureRules, CallSubject, FactSheet> Facts { get; init; } = (call, race, rules, subject) => RacePicture.For(call, race, rules, subject);

    /// <summary>On the race thread after every frame. Allocates nothing on ordinary frames.</summary>
    public void Watch(RaceState race)
    {
        var settings = _settings();
        _now = race.Now;
        if (!ReferenceEquals(_race, race) || _epoch != race.Epoch) Begin(race);
        LearnWords(race, settings.Engineer);
        Listen(race);
        _moment.Look(race, settings.Engineer);
        if (!_moment.InBox) _toldInBox = 0;
        if (_moment.Busy && _remark is { Urgency: > 1 }) StopForDriver();
        if (_call is not null && _remark is not { Urgency: 0 } && _line.State == LineState.Listening) Stop("the driver speaks");
        _garage.HasToWait = _desk?.IsAtWork(race) == true;
        WatchOrder(race);
        _tips.TellsTimes = !IsOff(race, settings.Engineer, TipNotice.LapTimes);
        LookAround(race, settings.Engineer.TalkLevel);
        EarnCredit(race, settings.Engineer.TalkLevel);
        if (_phrases is not null && !SpeakAnswer(race, settings)) Speak(race, settings);
        Point(race);
        ChooseTap(race);
        if (_now < _nextVerdict) return;
        _nextVerdict = _now + 1;
        Calls.Judge(race);
        KeepAnEye(race);
    }

    private void Begin(RaceState race)
    {
        (_race, _epoch, _event) = (race, race.Epoch, race.Events.LastNumber);
        foreach (var notice in _notices) notice.Begin();
        Calls.Begin(race);
        _moment.Reset();
        (_credit, _creditAt, _began, _nextVerdict, Pointed) = (1, _now, _now, 0, PointedCar.None);
        // What he is saying just now belongs to nobody any more.
        (_for, _remark) = (null, null);
        ForgetAnswers();
    }

    /// <summary>The language of what he says next: that of the question, before the settings know of it.</summary>
    private Language LanguageOf(EngineerSettings settings) => Languages.Parse(_line.LanguageNow is { Length: > 0 } now ? now : settings.Language);

    /// <summary>With every frame, so nothing is made here.</summary>
    private void LearnWords(RaceState race, EngineerSettings settings)
    {
        if (_words != (LanguageOf(settings), settings.Character, race.Epoch)) Learn(race, LanguageOf(settings), settings.Character);
    }

    /// <summary>Reading the lists of words takes a moment: on the worker. Until they are there he says nothing.</summary>
    private void Learn(RaceState race, Language language, Character character)
    {
        var known = _phrases is not null && _words.Language == language && _words.Character == character;
        _words = (language, character, race.Epoch);
        if (known) return;
        _phrases = null;
        // What was made ready is in the old words.
        foreach (var notice in _notices)
            if (notice.Waits is { } remark) remark.Made = null;
        race.InBackground(() =>
        {
            var time = new SpeakingTime(language);
            var phrases = new Phrases(language, character, time);
            phrases.Say("radio.copy", new FactSheet(default, sendNames: false));
            return (phrases, time);
        }, made => (_phrases, _time) = made);
    }

    // ---- what is worth saying ----

    private void LookAround(RaceState race, TalkLevel level)
    {
        while (race.Events.TryNext(ref _event, out var happened))
        {
            if (happened.Car >= 0 && happened.Car == race.Me) NoteOwn(race, happened);
            foreach (var notice in _notices)
            {
                if (notice.Faults >= MostFaults) continue;
                try
                {
                    notice.Hear(race, happened);
                }
                catch (Exception error)
                {
                    Fail(notice, error);
                }
            }
        }
        foreach (var notice in _notices)
        {
            if (_now < notice.NextLook || notice.Faults >= MostFaults) continue;
            (notice.NextLook, notice.Clock, notice.Lead, notice.Level, notice.Silence) = (_now + notice.Every, _now, _lead, level, _now - Math.Max(_silentSince, _began));
            try
            {
                notice.Look(race);
            }
            catch (Exception error)
            {
                Fail(notice, error);
            }
        }
    }

    /// <summary>One kind that goes wrong again and again is quiet for the rest of the session. The others go on.</summary>
    private static void Fail(Notice notice, Exception error)
    {
        Log.Error($"director, {notice.Kind}", error);
        notice.Faults++;
        notice.Drop("something went wrong in the app");
    }

    // ---- when ----

    /// <summary>His share grows with the laps.</summary>
    private void EarnCredit(RaceState race, TalkLevel level)
    {
        var passed = _now - _creditAt;
        _creditAt = _now;
        if (passed is not (> 0 and < 60) || race.Me < 0) return;
        var lap = Notice.LapTime(race);
        _credit = Math.Min(MostCredit, _credit + ((float)passed / Math.Min(lap, LongestLap) * ShareOf(race, level) * (lap < Notice.HalfLap ? 0.5f : 1)));
    }

    /// <summary>Calls a lap of all that can wait. What he works on with the driver is no part of it, or praise and notes would use it up: that has a measure of its own, see <see cref="TipNotice"/>.</summary>
    private static float ShareOf(RaceState race, TalkLevel level) => level == TalkLevel.Quiet ? 0.2f : race.Session.IsRace ? 1.5f : level == TalkLevel.Normal ? 1 : 3;

    /// <summary>The most urgent remark first, among equals the one that is over soonest. When its place comes soon, nothing else is said before it.</summary>
    private void Speak(RaceState race, AppSettings settings)
    {
        Span<int> order = stackalloc int[_notices.Length];
        var count = 0;
        for (var i = 0; i < _notices.Length; i++)
        {
            var notice = _notices[i];
            if (notice.Waits is not { Fate: Fate.Waits } remark) continue;
            if (Veto(race, notice, remark, settings.Engineer) is { } never) KeepBack(race, settings, notice, remark, never);
            else if (_now > remark.Until) KeepBack(race, settings, notice, remark, remark.Why.Length > 0 ? remark.Why : NoPlace);
            else
            {
                var at = count++;
                for (; at > 0 && _notices[order[at - 1]].Waits is { } before && (before.Urgency > remark.Urgency || (before.Urgency == remark.Urgency && before.Until > remark.Until)); at--) order[at] = order[at - 1];
                order[at] = i;
            }
        }
        foreach (var i in order[..count])
        {
            var notice = _notices[i];
            try
            {
                if (notice.Waits is { } remark && Try(race, settings, notice, remark)) return;
            }
            catch (Exception error)
            {
                Fail(notice, error);
            }
        }
    }

    private const string NoPlace = "no quiet place in time";

    /// <summary>He keeps it to himself. The driver can read it after the race, so it gets its words all the same.</summary>
    private void KeepBack(RaceState race, AppSettings settings, Notice notice, Remark remark, string why)
    {
        try
        {
            if (remark.Made is null) Make(race, settings, notice, remark, 0);
            notice.Close(race, remark, Fate.HeldBack, "", why);
        }
        catch (Exception error)
        {
            Fail(notice, error);
        }
    }

    /// <summary>Why this will not be said in this session, null when it may.</summary>
    private string? Veto(RaceState race, Notice notice, Remark remark, EngineerSettings settings)
    {
        // "Tell me when he pits": the order and the news are the same sentence.
        if (_spokenOf is { Remark: { } before } && before.Call == remark.Call && before.Subject.Car == remark.Subject.Car && _now - _spokenOf.At < Twice && !ReferenceEquals(_spokenOf.Notice, notice)) return "he had just said it";
        if (_desk?.KeepsTimesBack == true && TellsTimes(remark.Call)) return "a setup test was running: first he feels, then he hears times";
        if (settings.LeaveFlagsToGame && race.Frame.Sim == Sim.LeMansUltimate && notice.GameSaysIt(remark)) return "left to the voice of the game";
        if (!notice.MayBeSilenced(remark)) return null;
        if (IsOff(race, settings, notice.Kind) || IsOff(race, settings, notice.KindOf(remark))) return "switched off by the driver";
        if (Calls.IsSilent(remark, notice.StartsSilent(remark))) return "such forecasts have to prove themselves first";
        return remark.Urgency <= 1 ? null : _quiet || _now < _quietUntil ? "he was asked to be quiet" : notice.From(remark.Urgency) > settings.TalkLevel ? "not at this talk level" : null;
    }

    private static bool IsOff(RaceState race, EngineerSettings settings, string kind) => race.Orders.Muted.Contains(kind) || settings.SilentKinds.Contains(kind);

    private static bool TellsTimes(string call) => call.StartsWith("lap.", StringComparison.Ordinal) || call.StartsWith("pace.", StringComparison.Ordinal) || call.StartsWith("coach", StringComparison.Ordinal) || call.StartsWith("tip.", StringComparison.Ordinal);

    /// <summary>Says it when this is the moment. True = nothing else may come before it.</summary>
    private bool Try(RaceState race, AppSettings settings, Notice notice, Remark remark)
    {
        var urgent = remark.Urgency == 0;
        if (urgent ? _remark is { Urgency: 0 } || _line.State == LineState.Listening && _now < remark.Latest : _call is not null || _line.State != LineState.Silent) return true;
        var free = _moment.InBox && _toldInBox < MostInBox;
        // He waits for a yes, and whatever is said now would be what the driver answers.
        if (!urgent && WaitsForOrder) return false;
        // What cannot wait only waits for a fact that is missing.
        if (_now < remark.NotBefore && (!urgent || remark.Made is null)) return false;
        var counts = notice.Counts && remark.Urgency > 1 && !free;
        var pause = race.Session.IsRace ? Pause[remark.Urgency] : Math.Min(PauseInPractice, Pause[remark.Urgency]);
        if (!urgent && _now - _silentSince < (free ? Math.Min(PauseInBox, pause) : counts && Notice.LapTime(race) is < Notice.HalfLap and var lap ? Math.Max(lap, pause) : pause)) return false;
        if (!race.Frame.Player.Driving && !notice.InGarage) return false;
        // On the way to the pits he hears of the stop, and nothing that has time.
        if (remark.Urgency > 2 && _stops.IsCalling(race))
        {
            remark.Why = "he was told to come in";
            return false;
        }
        if (counts && _credit < remark.Urgency - 2)
        {
            remark.Why = "he had said enough in these laps";
            return false;
        }
        if (!float.IsNaN(remark.Before) && !IsAtItsPlace(race, settings, notice, remark, out var isSoon)) return isSoon;
        var room = _moment.Room(remark.Urgency, remark.Needs + _lead, notice.IsAboutTraffic);
        // What was made ready is too long for this place. There may be shorter words, and here is better than a corner later.
        if (float.IsNaN(room) && !urgent && remark.Needs > Shortest && _moment.Why.Length == 0 && _now >= remark.NotShorterBefore) (room, remark.NotShorterBefore) = (_moment.Room(remark.Urgency, Shortest + _lead, notice.IsAboutTraffic), _now + 1);
        if (float.IsNaN(room) && urgent && _now >= remark.Latest) room = 0;
        // He has just spoken and waits for this: it comes like every other answer, and where there is little room in its short form.
        var isAnswer = float.IsNaN(room) && notice.IsAnswer(remark) && !(_moment.Busy && _now - remark.Clock < AnswerWithin);
        if (isAnswer) room = _moment.Next(1, 1) is { StartsIn: <= 0 } now ? now.Seconds : _lead;
        if (float.IsNaN(room) && remark.Call == "flag.last-lap" && remark.Until - _now < LastChance && !_moment.Busy) room = InAMoment + _lead;
        if (float.IsNaN(room))
        {
            // When it is not the place that is wrong but the situation, something else may be right in it: a word about this fight.
            var situation = _moment.Why.Length > 0;
            remark.Why = situation ? _moment.Why : NoPlace;
            if (!urgent) return !situation && Await(race, settings, notice, remark);
            if (remark.Latest - _now > 1) Announce(race, settings, notice, remark, 0);
            return true;
        }
        if (Make(race, settings, notice, remark, room - _lead) is not { Line: { } line } call)
        {
            (remark.Why, remark.NotBefore) = ("a fact for it was not known", _now + 1);
            return false;
        }
        remark.Needs = line.Seconds;
        if (!urgent && !isAnswer && line.Seconds + _lead > room) return Await(race, settings, notice, remark);
        if (counts) _credit--;
        if (free && !urgent) _toldInBox++;
        Say(race, call, notice, remark);
        return true;
    }

    /// <summary>A word that belongs right before a place waits for the last moment at which it is over in time. The voice may make it ready. Where there is no calm on the way there it is not said.</summary>
    /// <param name="isSoon">So soon that nothing else is said before it.</param>
    private bool IsAtItsPlace(RaceState race, AppSettings settings, Notice notice, Remark remark, out bool isSoon)
    {
        var (wait, room) = UntilLastChance(remark);
        // Nowhere on the way there is so much room: perhaps for shorter words.
        if (float.IsNaN(wait) && remark.Made is not null)
        {
            (remark.Made, remark.Needs) = (null, Shortest);
            (wait, room) = UntilLastChance(remark);
        }
        isSoon = wait < SoonIs;
        if (!(wait > 0) || !isSoon) return wait <= 0;
        Announce(race, settings, notice, remark, room);
        // Now it has its words, and he knows how long they take.
        wait = UntilLastChance(remark).Wait;
        if (wait > 0) remark.NotBefore = Math.Min(remark.NotBefore, _now + wait);
        return wait <= 0;
    }

    private (float Wait, float Room) UntilLastChance(Remark remark)
    {
        var last = _moment.Last(remark.Before, remark.Needs + _lead);
        return (last.StartsIn + Math.Max(0, last.Seconds - remark.Needs - _lead - Early), last.Seconds - _lead);
    }

    /// <summary>Its place comes later. When it comes soon, nothing else is said before.</summary>
    private bool Await(RaceState race, AppSettings settings, Notice notice, Remark remark)
    {
        var next = _moment.Next(remark.Urgency, remark.Needs + _lead);
        if (!(next.StartsIn < SoonIs)) return false;
        if (next.StartsIn > 1) Announce(race, settings, notice, remark, next.Seconds - _lead - 0.5f, next.StartsIn);
        return true;
    }

    /// <summary>It will be said in some seconds: the voice may make it ready. Its facts are looked at again now and then, and at the latest when its place comes: there it has to be the first.</summary>
    private void Announce(RaceState race, AppSettings settings, Notice notice, Remark remark, float room, float wait = 3)
    {
        if (_now < remark.NotBefore) return;
        var made = Make(race, settings, notice, remark, room);
        remark.NotBefore = _now + Math.Min(wait, made is null ? 1 : 3);
        if (made is not { Line: { } line } call || ReferenceEquals(call.Facts, _prepared?.Facts)) return;
        (remark.Needs, _prepared) = (line.Seconds, call);
        _line.Prepare(call);
    }

    // ---- the sentence ----

    private PictureRules Rules(AppSettings settings) => new(new Units(settings.Look.MetricUnits, settings.Look.Celsius), settings.Engineer.SendNames, settings.SetupLab.BoughtSetupsAllowed || StaysHere, Shelf);

    /// <summary>The sentence for this room, with the facts of this moment. What was made before is kept as long as it is still right. Null when a fact is missing.</summary>
    private Call? Make(RaceState race, AppSettings settings, Notice notice, Remark remark, float room)
    {
        var most = remark.Again ? 0 : _moment.Free ? room : Math.Min(room, _moment.Traffic ? InTraffic : Longest);
        var made = Sentence(race, settings, remark.Call, remark.Subject, most, remark.Made) ?? (remark.OrElse.Length > 0 ? Sentence(race, settings, remark.OrElse, remark.Subject, most, remark.Made) : null);
        if (made is null) return null;
        return remark.Made = made with { Room = Math.Max(0, room), Until = remark.Until, Free = notice.AnyWords && remark.Urgency > 2, Note = remark.Call == "note.play" ? _garage.Note : null };
    }

    private Call? Sentence(RaceState race, AppSettings settings, string name, in CallSubject subject, float room, Call? before)
    {
        if (subject.Order is { Words.Length: > 0 } order && name == "order.due") return new Call(name, NoFacts, Line: new Line(name, 1, order.Words, [], _time.Seconds(order.Words)));
        if (name is ReadsBack or AsksAgain or "pit.already") WithRow(subject.Facts!);
        var sheet = subject.Facts ?? name switch
        {
            "stop.count" => new FactSheet(default, sendNames: false).Block("stop").Add("count", subject.Event.Value, FactKind.Count),
            "rival.pits" when subject.Event.Value > 0 => Pitted(subject.Event),
            "box.changed" => StayOut(race),
            "plan.letter" => new FactSheet(default, sendNames: false).Block("plan").Word("letter", char.ToLowerInvariant((char)subject.Event.Value).ToString()),
            "pit.set" when _card.Taken is { } taken => taken,
            AsksToConfirm or PitCardNotice.TooLittle => WithRow(AsOnTheCard(race, Facts(name, race, Rules(settings), subject))),
            // Beside the fuel that is there what it takes to the flag, whatever the strategist makes of the half full tank.
            "check.fuel" => new FactSheet(Rules(settings).Units, sendNames: false).Block("fuel").Add("left", race.Fuel.Level, FactKind.Litres).Block("stint").Add("needs", MathF.Ceiling(race.Fuel.Level - (race.Fuel.Margin * race.Fuel.PerLap)), FactKind.Litres),
            "need.first" when _garage.Missing is { } need => new FactSheet(default, sendNames: false).Block("need").Word("first", need.Word),
            _ => Facts(name, race, Rules(settings), subject),
        };
        const float muchMore = 2;
        if (before is { Line: { } known } && before.Name == name && (known.Seconds <= room || room <= 0) && !(known.IsCut && room > before.Room + muchMore) && StillRight(known, sheet)) return before;
        return _phrases!.Say(name, sheet, room) is { } line ? new Call(name, sheet, Car: subject.Car, Line: line) : null;
    }

    private static readonly FactSheet NoFacts = new(default, sendNames: false);

    /// <summary>Behind a closed lane he hears why.</summary>
    private static FactSheet StayOut(RaceState race)
    {
        var sheet = new FactSheet(default, sendNames: false).Block("stop").Word("call", "stay_out");
        return race.Frame.PitsOpen ? sheet : sheet.Word("pit_lane", "closed");
    }

    /// <summary>Who has come in, see <see cref="Notice.Pitted"/>.</summary>
    private static FactSheet Pitted(in RaceEvent happened)
    {
        var sheet = new FactSheet(default, sendNames: false).Block((Side)happened.Value switch { Side.Ahead => "ahead", Side.Behind => "behind", _ => "leader" }).Word("pits", "lane");
        return happened.Before > 0 ? sheet.Add("stint", happened.Before, FactKind.Laps) : sheet;
    }

    /// <summary>The numbers of the sentence are still what the driver would call the same, and "the car behind" has not become the one ahead.</summary>
    private static bool StillRight(Line line, FactSheet now)
    {
        if (!line.Fits(now)) return false;
        foreach (var fact in line.Facts)
        {
            var found = false;
            foreach (var other in now.Facts) found |= other.Path == fact.Path && other.Text == fact.Text && (float.IsNaN(fact.Value) || MathF.Abs(other.Value - fact.Value) <= PlayOf(fact));
            if (!found) return false;
        }
        return true;
    }

    private static float PlayOf(in Fact fact) => fact.Kind switch
    {
        FactKind.Seconds => Math.Max(0.3f, fact.Value * 0.15f), FactKind.Laps => fact.Value > 5 ? 0.5f : 0.2f, FactKind.SecondsPerLap => 0.1f, FactKind.Litres or FactKind.Percent or FactKind.Celsius => 1, FactKind.LitresPerLap => 0.05f, FactKind.Minutes => 1, _ => 0,
    };

    // ---- on the air ----

    private void Say(RaceState race, Call call, Notice? notice = null, Remark? remark = null)
    {
        if (_call is not null) WasCut(race, "", "something more urgent");
        (_call, _for, _remark, _saidAt, _stopped) = (call, notice, remark, _now, null);
        if (AsksForPress(call.Name)) _put = _pits.Proposal;
        // A question of his own is a new one: what was not clear about the last one says nothing here.
        if (AsksForPress(call.Name) && notice is not null) (_isAskedTwice, _isDoubted) = (false, false);
        if (remark is not null) (remark.Fate, remark.Reasons) = (Fate.Speaks, IsAdvice(remark.Call) ? race.Strategy.Reasons : null);
        (_point, _pointBy) = (call.Car, _now + PointWithin);
        _line.Say(call);
    }

    /// <summary>It comes from the strategist.</summary>
    private static bool IsAdvice(string call) => call.Split('.') is ["box" or "plan" or "goal" or "door" or "saving" or "tyres", ..];

    /// <summary>What has become of the last call.</summary>
    private void Listen(RaceState race)
    {
        var last = _line.Last;
        if (!ReferenceEquals(last, _last))
        {
            (_last, _silentSince) = (last, _now);
            HasHeard(last);
            // Of a race on another track he may have spoken too: there the corner has another number.
            if (last?.Facts.LastOrDefault(fact => fact.Kind == FactKind.Where) is { Where: { Kind: not PlaceKind.Unknown, Fraction: >= 0 } place }
                && race.Track.PlaceAt(place.Fraction) is var here && here.Turn == place.Turn && (place.Name.Length == 0 || here.Name == place.Name)) _spokenPlace = (place.Fraction, _now);
            // Out of a conversation: the words are the AI's own.
            if (last is { Call: null, Text.Length: > 0 }) _again = new Call(SayItAgain, NoFacts, Line: new Line(SayItAgain, 1, last.Text, last.Facts, _time.Seconds(last.Text)));
            if (last is not null && _call is { } call && ReferenceEquals(last.Call?.Facts, call.Facts)) HasSaid(race, last, call);
        }
        if (_call?.Line is { } line && _line.State == LineState.Silent && _now - _saidAt > VoiceIsLost + line.Seconds) WasCut(race, "", "the voice did not come");
    }

    private void HasSaid(RaceState race, Spoken spoken, Call call)
    {
        var took = (float)(_now - _saidAt);
        if (spoken.Text.Length > 0)
        {
            _again = call;
            if (call.Name == AsksForNote) _noteAsked = _now;
        }
        if (!spoken.Whole)
        {
            // The driver has something else in mind now: the rest of a longer answer is of no interest any more. But not the answer that has taken its place.
            if (_for is null && _stopped != MakesRoom) _answers.Clear();
            if (_stopped is null) _cut = (_for, _remark, _now, took - _lead);
            WasCut(race, spoken.Text, _stopped ?? (spoken.Text.Length == 0 ? "the voice did not come" : "the driver cut him off"));
            return;
        }
        // From the real length he learns the pace of the voice, and from the rest how long the first sound takes.
        var seconds = float.IsNaN(spoken.Seconds) ? took - _lead : spoken.Seconds;
        _time.Learn(spoken.Text, seconds);
        _lead += (Math.Clamp(took - seconds, 0, 1.5f) - _lead) / 4;
        End(race, Fate.Said, spoken.Text, "");
    }

    /// <summary>The driver had to brake or had a question. What is over soon is said once more, shorter; the rest is not that important.</summary>
    private void WasCut(RaceState race, string text, string why)
    {
        var call = _call!;
        if (call.Line is { Text.Length: > 0 } line && text.Length >= MostlyHeard * line.Text.Length) End(race, Fate.Said, text, "");
        else if (_for is { } notice && _remark is { Urgency: <= 2, Again: false } remark && _now < remark.Until && ReferenceEquals(notice.Waits, remark))
        {
            (remark.Fate, remark.Again, remark.Made, remark.NotBefore, remark.Why) = (Fate.Waits, true, null, _now + 1, why);
            if (notice.Counts && remark.Urgency > 1) _credit++;
            (_call, _for, _remark) = (null, null, null);
        }
        else End(race, Fate.CutOff, text, why);
    }

    private void End(RaceState race, Fate fate, string text, string why)
    {
        var (call, notice, remark) = (_call, _for, _remark);
        (_call, _for, _remark) = (null, null, null);
        if (fate == Fate.Said && call is not null)
        {
            _gaps.Heard(race, call);
            _place.Heard(call);
        }
        if (notice is null || remark is null) return;
        notice.Close(race, remark, fate, text, why);
        if (fate != Fate.Said) return;
        _spokenOf = (notice, remark, _now);
        // "P four, one place down" does not say why.
        if (remark.Call != "place.lost" && (remark.Subject.Event.Kind, remark.Subject.Event.Number) == (_puzzle.Kind, _puzzle.Number)) _puzzle = default;
    }

    /// <summary>He has to brake sooner than on a normal lap. A sentence that is nearly over goes on.</summary>
    private void StopForDriver()
    {
        if (_call?.Line is { } line && line.Seconds - (_now - _saidAt - _lead) >= NearlyDone) Stop("he had to brake");
    }

    private void Stop(string why)
    {
        if (_call is not null && _stopped is not null) return;
        _stopped = _call is null ? null : why;
        _line.Stop();
    }
}
