using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>
/// Decides what is worth saying, and when. It watches the race after every frame, chooses a quiet moment on the track, and
/// keeps count, so that he never talks too much, never twice, and never about something that is over. It works without any AI.
/// </summary>
public sealed partial class Director
{
    /// <summary>Seconds of silence after any speech, by urgency: ears need time to come back to the car.</summary>
    private static readonly double[] Pause = [0, 0, 8, 20, 30];
    /// <summary>He may be this many calls ahead of his share: two that belong together, after a long silence.</summary>
    private const float MostCredit = 2;
    /// <summary>A lap counts as at least and at most so many seconds: two laps are a quarter of an hour on the Nordschleife and half a minute on a short oval.</summary>
    private const float ShortestLap = 60, LongestLap = 150, UsualLap = 100;
    private const int MostFaults = 3;
    /// <summary>Seconds: how far he looks ahead for a place, and for which one he lets nothing else come first.</summary>
    private const float LooksAhead = 12;
    /// <summary>Seconds: a voice that has not begun by then does not come, and what is nearly over may go on although the driver brakes.</summary>
    private const double VoiceIsLost = 6, NearlyDone = 0.6;

    private readonly IVoiceLine _line;
    private readonly IPitDesk _pits;
    private readonly Func<AppSettings> _settings;
    private readonly Notice[] _notices;
    private readonly Moment _moment = new();
    private readonly HashSet<string> _off = [];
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
    /// <summary>What was said last, to say it again and to prove it.</summary>
    private Call? _said;
    private Spoken? _last;
    private double _saidAt, _speaksSince = double.NaN, _silentSince, _creditAt;
    /// <summary>Calls he may make, and seconds from the decision to the first word.</summary>
    private float _credit = 1, _lead = 0.3f;
    private bool _stopped;

    public Director(IVoiceLine line, IPitDesk pits, Func<AppSettings> settings) : this(line, pits, settings, [])
    {
    }

    internal Director(IVoiceLine line, IPitDesk pits, Func<AppSettings> settings, Notice[] notices)
    {
        (_line, _pits, _settings, _notices) = (line, pits, settings, notices);
        foreach (var notice in _notices) notice.Log = Calls;
    }

    /// <summary>Everything he has said or held back in this session.</summary>
    public CallLog Calls { get; } = new();

    /// <summary>The car he speaks of right now.</summary>
    public PointedCar Pointed { get; private set; } = PointedCar.None;

    /// <summary>The driver has said in two sessions that he does not want to hear of this kind: it belongs into <see cref="EngineerSettings.SilentKinds"/>. On the race thread.</summary>
    public event Action<string>? SwitchedOff;

    /// <summary>Where the facts come from.</summary>
    internal Func<string, RaceState, PictureRules, CallSubject, FactSheet> Facts { get; init; } = RacePicture.For;

    /// <summary>On the race thread after every frame. Allocates nothing on ordinary frames.</summary>
    public void Watch(RaceState race)
    {
        var settings = _settings();
        _now = race.Now;
        if (!ReferenceEquals(_race, race) || _epoch != race.Epoch) Begin(race);
        if (_words != (Languages.Parse(settings.Engineer.Language), settings.Engineer.Character, race.Epoch)) LearnWords(race, settings.Engineer);
        Listen();
        _moment.Look(race, settings.Engineer);
        if (_moment.Busy && _remark is { Urgency: > 1 } && settings.Engineer.SpeakPlace != SpeakPlace.Anywhere) StopForDriver();
        LookAround(race);
        EarnCredit(race, settings.Engineer.TalkLevel);
        if (_phrases is not null) Speak(race, settings);
        if (_now < _nextVerdict) return;
        _nextVerdict = _now + 1;
        Calls.Judge(race);
    }

    private void Begin(RaceState race)
    {
        if (!ReferenceEquals(_race, race))
        {
            race.Ending += Calls.Store;
            race.Kept += Calls.Store;
        }
        (_race, _epoch, _event) = (race, race.Epoch, race.Events.LastNumber);
        foreach (var notice in _notices)
        {
            notice.Drop("another session began");
            notice.Reset();
            (notice.NextLook, notice.Faults) = (0, 0);
        }
        Calls.Begin(race);
        _moment.Reset();
        _off.Clear();
        (_credit, _creditAt, _nextVerdict) = (1, _now, 0);
        Pointed = PointedCar.None;
    }

    /// <summary>Reading the lists of words takes a moment: on the worker. Until they are there he says nothing.</summary>
    private void LearnWords(RaceState race, EngineerSettings settings)
    {
        var (language, character) = (Languages.Parse(settings.Language), settings.Character);
        var known = _phrases is not null && _words.Language == language && _words.Character == character;
        _words = (language, character, race.Epoch);
        if (known) return;
        _phrases = null;
        race.InBackground(() =>
        {
            var time = new SpeakingTime(language);
            var phrases = new Phrases(language, character, time);
            phrases.Say("radio.copy", new FactSheet(default, sendNames: false));
            return (phrases, time);
        }, made => (_phrases, _time) = made);
    }

    // ---- what is worth saying ----

    private void LookAround(RaceState race)
    {
        while (race.Events.TryNext(ref _event, out var happened))
        {
            if (happened.Kind is RaceEventKind.IncidentPoints or RaceEventKind.OffTrack && happened.Car == race.Me) _moment.Trouble(_now);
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
            notice.NextLook = _now + notice.Every;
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
        Log.Error($"engineer, {notice.Kind}", error);
        notice.Faults++;
        notice.Drop("something went wrong in the app");
    }

    // ---- when ----

    /// <summary>His share grows with the race: one call per lap, per two laps or per five.</summary>
    private void EarnCredit(RaceState race, TalkLevel level)
    {
        var passed = _now - _creditAt;
        _creditAt = _now;
        if (passed is not (> 0 and < 60) || race.Me < 0) return;
        var lap = race.Pace[race.Me].Typical is > 0 and var usual ? Math.Clamp(usual, ShortestLap, LongestLap) : UsualLap;
        _credit = Math.Min(MostCredit, _credit + ((float)passed / (lap * (level switch { TalkLevel.Talkative => 1, TalkLevel.Normal => 2, _ => 5 }))));
    }

    /// <summary>The most urgent remark first, among equals the oldest. When its place comes soon, nothing else is said before it.</summary>
    private void Speak(RaceState race, AppSettings settings)
    {
        Span<int> order = stackalloc int[_notices.Length];
        var count = 0;
        for (var i = 0; i < _notices.Length; i++)
        {
            var notice = _notices[i];
            if (notice.Waits is not { Fate: Fate.Waits } remark) continue;
            if (Veto(notice, remark, settings.Engineer, race.Frame.Sim) is { } never) notice.Close(race, remark, Fate.HeldBack, "", never);
            else if (_now > remark.Until) notice.Close(race, remark, Fate.HeldBack, "", remark.Why.Length > 0 ? remark.Why : "no quiet place in time");
            else
            {
                var at = count++;
                for (; at > 0 && _notices[order[at - 1]].Waits is { } before && (before.Urgency > remark.Urgency || (before.Urgency == remark.Urgency && before.Clock > remark.Clock)); at--) order[at] = order[at - 1];
                order[at] = i;
            }
        }
        foreach (var i in order[..count])
        {
            var notice = _notices[i];
            try
            {
                if (Try(race, settings, notice, notice.Waits!)) return;
            }
            catch (Exception error)
            {
                Fail(notice, error);
            }
        }
    }

    /// <summary>Why this will not be said in this session, null when it may.</summary>
    private string? Veto(Notice notice, Remark remark, EngineerSettings settings, Sim game)
    {
        if (settings.LeaveFlagsToGame && game == Sim.LeMansUltimate && notice.GameSaysIt) return "left to the voice of the game";
        if (!notice.MayBeSilenced) return null;
        if (_off.Contains(notice.Kind) || settings.SilentKinds.Contains(notice.Kind)) return "switched off by the driver";
        if (Calls.IsSilent(remark, notice.StartsSilent)) return "forecasts like this one were too often wrong";
        return remark.Urgency == 0 ? null : _quiet ? "he was asked to be quiet" : notice.From(remark.Urgency) > settings.TalkLevel ? "too little for this talk level" : null;
    }

    /// <summary>Says it when this is the moment. True = nothing else may come before it.</summary>
    private bool Try(RaceState race, AppSettings settings, Notice notice, Remark remark)
    {
        var urgent = remark.Urgency == 0;
        if (urgent ? _remark is { Urgency: 0 } : _call is not null || _line.State != LineState.Silent) return true;
        if (!urgent && (_now - _silentSince < Pause[remark.Urgency] || _now < remark.NotBefore)) return false;
        if (notice.Counts && remark.Urgency > 1 && _credit < remark.Urgency - 2)
        {
            remark.Why = "he has said enough in these laps";
            return false;
        }
        if (!race.Frame.Player.Driving && !notice.InGarage) return false;
        var room = _moment.Room(remark.Urgency, remark.Needs + _lead, notice.IsAboutTraffic);
        if (float.IsNaN(room) && urgent && _now >= remark.Latest) room = 0;
        if (float.IsNaN(room))
        {
            remark.Why = _moment.Why.Length > 0 ? _moment.Why : "no quiet place in time";
            return urgent || Await(race, settings, remark);
        }
        if (Make(race, settings, remark, room - _lead) is not { Line: { } line } call)
        {
            (remark.Why, remark.NotBefore) = ("the facts for it are not known", _now + 1);
            return false;
        }
        remark.Needs = line.Seconds;
        if (!urgent && line.Seconds + _lead > room) return Await(race, settings, remark);
        if (notice.Counts && remark.Urgency > 1) _credit--;
        (_for, _remark, remark.Fate) = (notice, remark, Fate.Speaks);
        Say(call);
        return true;
    }

    /// <summary>Its place comes later. Shortly before, the voice may make the sentence ready.</summary>
    private bool Await(RaceState race, AppSettings settings, Remark remark)
    {
        var next = _moment.Next(remark.Needs + _lead);
        if (_moment.Shut || !(next.StartsIn < LooksAhead)) return false;
        if (_now >= remark.NotBefore && Make(race, settings, remark, next.Seconds - _lead) is { Line: { } line } call && !ReferenceEquals(call, _prepared))
        {
            (remark.Needs, remark.NotBefore, _prepared) = (line.Seconds, _now + 3, call);
            _line.Prepare(call);
        }
        return true;
    }
}
