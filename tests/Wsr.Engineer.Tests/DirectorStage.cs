using System.Reflection;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Talk;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>A mouth that needs as long for a sentence as a real one, on the clock of the race.</summary>
internal sealed class StageLine : IVoiceLine
{
    private double _now, _from, _until;
    private Call? _call;

    /// <summary>Seconds until the first sound, and whether the driver holds the talk button.</summary>
    public float Lead { get; init; } = 0.25f;
    public bool Listening { get; set; }
    /// <summary>The voice is broken: nothing is ever said.</summary>
    public bool Broken { get; set; }

    public List<(double From, double Until, string Text, Call Call)> Heard { get; } = [];
    public List<Call> Prepared { get; } = [];
    /// <summary>How much of the sentence on the air is over.</summary>
    public float Share => _call is null ? 1 : (float)Math.Clamp((_now - _from) / (_until - _from), 0, 1);
    public LineState State => Listening ? LineState.Listening : _call is not null ? LineState.Speaking : LineState.Silent;
    public Spoken? Last { get; private set; }

    public void Prepare(Call call) => Prepared.Add(call);

    public void Say(Call call)
    {
        if (_call is not null) Stop();
        if (Broken) return;
        (_call, _from, _until) = (call, _now + Lead, _now + Lead + SecondsOf(call));
    }

    public void Stop()
    {
        if (_call is not { } call) return;
        var share = Math.Clamp((_now - _from) / Math.Max(0.1, _until - _from), 0, 1);
        End(call.Line!.Text[..(int)(call.Line.Text.Length * share)], whole: false);
    }

    /// <summary>Time goes on. Before every look of the director.</summary>
    public void Step(double now)
    {
        _now = now;
        if (_call is { } call && now >= _until) End(call.Line!.Text, whole: true);
    }

    private static float SecondsOf(Call call) => call.Line!.Seconds + (call.Note is { } note ? note.Pcm.Length / 2f / note.SampleRate : 0);

    private void End(string text, bool whole)
    {
        var call = _call!;
        _call = null;
        Last = new Spoken(text, call, whole) { Seconds = (float)Math.Max(0, _now - _from), Facts = call.Line!.Facts };
        if (text.Length > 0) Heard.Add((_from, _now, text, call));
    }
}

/// <summary>The card with the settings for the next stop, as the app keeps it: the game shows them a second after the driver has pressed.</summary>
internal sealed class StageDesk : IPitDesk
{
    public bool Supported { get; set; } = true;
    public PitDeskState State { get; set; }
    public PitProposal? Proposal { get; private set; }
    public int Proposed { get; private set; }

    public void Propose(PitProposal proposal)
    {
        (Proposal, State) = (proposal, PitDeskState.Waiting);
        Proposed++;
    }

    public void Confirm() => State = PitDeskState.Set;

    public void Dismiss() => (Proposal, State) = (null, PitDeskState.Nothing);
}

/// <summary>Puts conclusions into the race state that a test wants to be there. The race state itself lets nobody do that.</summary>
internal static class Planted
{
    /// <summary>
    /// Thirty-five minutes with one of everything: contacts, two places where many go off, a slippery stretch, a stop with a slow way to
    /// the box and a late launch, a penalty, a rival with a repair flag.
    /// </summary>
    public static readonly DemoScript Trouble = DemoScript.Busy with
    {
        Field = [(DemoScript.Gtp, 14), (DemoScript.Lmp2, 8), (DemoScript.Gt3, 12)], Player = 6, Seed = 41, RaceSeconds = 2100, FuelAtStart = 0.5f,
        Incidents = [new(330, 4, IncidentCause.CarContact), new(1000, 4, IncidentCause.LossOfControl)],
        Plants =
        [
            new(PlantKind.OffTrack, 60, 2400, Place: 0.33f, Strength: 0.05f), new(PlantKind.OffTrack, 60, 2400, Place: 0.88f, Strength: 0.05f), new(PlantKind.SlowPlace, 1370, 1900, Place: 0.55f, Length: 0.08f, Strength: 0.12f),
            new(PlantKind.LateLaunch, 0, 2400, Car: 6, Strength: 8), new(PlantKind.SlowApproach, 0, 2400, Car: 6, Strength: 5), new(PlantKind.Penalty, 1800, 1860, Car: 6, Place: (float)PenaltyReason.PitSpeeding),
            new(PlantKind.RepairFlag, 900, 1200, Car: 7, Strength: 20),
        ],
    };

    /// <summary>
    /// Five minutes on an oval with laps of 29 seconds, forty cars of four classes, and he drives the second fastest. Everything that is measured in laps or
    /// minutes elsewhere is over here before it has begun: in a race like this one he said not a word between the start and the flag.
    /// </summary>
    public static readonly DemoScript ShortOval = new()
    {
        Track = new DemoTrack("Demo Speedway", 2345, new Bend(0.13f, 560, 190), new Bend(0.63f, 560, 190)),
        Field =
        [
            (new("GTP", "Demo Prototype", "demogtp", 4029, 0xFFDA59, 91.5f, 48, 0.0019f, 1500, 23, 1.05f, 88), 10), (new("GTE", "Demo GTE", "demogte", 100, 0x33CEFF, 82, 38, 0.0006f, 1200, 18, 1, 90), 11),
            (new("M2", "Demo M2", "demom2", 4073, 0xFF5888, 73.5f, 32, 0, 900, 15, 0.9f, 60), 9), (new("MX-5 Cup", "Demo MX-5", "demomx5", 74, 0xAE6BFF, 60.5f, 24, 0, 700, 13, 0.6f, 45), 10),
        ],
        Player = 16, Seed = 19, RaceSeconds = 300, FuelAtStart = 0.5f,
    };

    /// <summary>Invented cars of the same pace stay beside each other for whole laps, real ones do not: here only who goes by is beside him.</summary>
    public static void Apart(Frame frame, RaceInfo info)
    {
        ref readonly var mine = ref frame.PlayerCar;
        for (var car = 0; car < frame.CarCount; car++)
            if (car != frame.PlayerIndex && info.Driver(car)?.ClassId != info.Driver(frame.PlayerIndex)?.ClassId && LapPlace.Apart(frame.Cars[car].LapFraction, mine.LapFraction) * info.Track.LengthMetres < 4.5f) return;
        frame.Player.Beside = SideBySide.Clear;
    }

    public static void Set<T>(object module, string name, T value) => module.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)!.SetValue(module, value);

    /// <summary>The part of a module that keeps a conclusion for it.</summary>
    public static object Inside(object module, string field) => module.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(module)!;

    /// <summary>The strategist sleeps: in his place the test says what he says, and nothing changes behind its back.</summary>
    public static void Silence(RaceState race) => race.WithoutStrategist();

    /// <summary>A plan like the one a simulated driver follows: he comes in on the last lap his fuel allows.</summary>
    public static void Strategy(RaceState race)
    {
        if (race.Me < 0 || !race.Session.IsRace || race.Session.Phase != SessionPhase.Racing || !(race.Fuel.PerLap > 0) || race.Finish.LapsTotal < 0)
        {
            Set<StopOption?>(race.Strategy, nameof(StrategyDesk.Plan), null);
            Set(race.Strategy, nameof(StrategyDesk.Window), (-1, -1));
            return;
        }
        ref readonly var car = ref race.Frame.PlayerCar;
        var (lap, atLine) = (car.Lap, (race.Fuel.Level / race.Fuel.PerLap) + car.LapFraction);
        var stops = new List<PlannedStop>();
        var full = race.Fuel.Capacity / race.Fuel.PerLap;
        for (var (at, left) = (lap, atLine); stops.Count < 20; left = full)
        {
            at += left < 1.6f ? 0 : (int)MathF.Floor(left - 1.6f) + 1;
            if (at >= race.Finish.LapsTotal) break;
            stops.Add(new PlannedStop(at, Math.Min(race.Fuel.Capacity - (2 * race.Fuel.PerLap), (race.Finish.LapsTotal - at + 1) * race.Fuel.PerLap), float.NaN, 'D'));
            at++;
        }
        if (race.Strategy.Plan is not { } old || !old.Stops.SequenceEqual(stops)) Set<StopOption?>(race.Strategy, nameof(StrategyDesk.Plan), new StopOption { Stops = stops });
        Set(race.Strategy, nameof(StrategyDesk.Window), stops.Count == 0 ? (0, 0) : (Math.Max(1, stops[0].Lap - 4), stops[0].Lap));
        Goal(race);
    }

    /// <summary>Push when somebody is close behind, hold when nobody is near.</summary>
    private static void Goal(RaceState race)
    {
        if (race.Session.TimeGone < race.Session.TimeLimit / 3 || race.Standings.Mine is not { } mine) return;
        var rows = mine.Rows;
        var at = 0;
        while (at < rows.Length && rows[at].Car != race.Me) at++;
        if (at == rows.Length) return;
        var ahead = at == 0 ? float.NaN : rows[at].Interval;
        var behind = at + 1 < rows.Length ? rows[at + 1].Interval : float.NaN;
        var lap = race.Frame.PlayerCar.Lap;
        var goal = behind < 2.5f ? new PaceGoal(GoalKind.Push, GoalReason.CarBehindIsAThreat, rows[at + 1].Car, ahead, behind, float.NaN, lap)
            : ahead < 2.5f ? new PaceGoal(GoalKind.Push, GoalReason.CarAheadIsInReach, rows[at - 1].Car, ahead, behind, float.NaN, lap)
            : !(ahead < 8) && !(behind < 8) ? new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, ahead, behind, float.NaN, lap) : race.Strategy.Goal;
        if (goal.Kind != race.Strategy.Goal.Kind && lap - race.Strategy.Goal.SinceLap >= 2) Set(race.Strategy, nameof(StrategyDesk.Goal), goal);
    }
}
