using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Tests;
using Wsr.Engineer.Words;

namespace Wsr.Lab;

/// <summary>
/// Plays a simulated race or a recording and prints everything the engineer says on his own, when and where, and what he keeps
/// to himself and why. For reading like a driver: is every line worth hearing, right, short, and at the right place?
/// </summary>
internal static class EngineerReport
{
    /// <summary>Races to choose from. "trouble" has one of everything that can go wrong; a test holds what he says in it.</summary>
    private static readonly Dictionary<string, DemoScript> Scenes = new()
    {
        ["iracing"] = DemoScript.Dry with { Incidents = [new(700, 1, IncidentCause.OffTrack)] },
        ["lmu"] = DemoScript.Dry with { Sim = Sim.LeMansUltimate, Player = 13 },
        ["calm"] = DemoScript.Dry with { Field = [(DemoScript.Gtp, 3), (DemoScript.Lmp2, 2), (DemoScript.Gt3, 6)], Player = 6, Seed = 5 }, ["alone"] = DemoScript.Dry with { Field = [(DemoScript.Gt3, 1)], Player = 0 },
        ["busy"] = DemoScript.Busy,
        ["gt3"] = DemoScript.Busy with { Player = 45, Seed = 31 },
        ["drying"] = DemoScript.Drying with { Field = DemoScript.Busy.Field },
        ["rain"] = DemoScript.RainBegins with { Field = DemoScript.Busy.Field },
        ["trouble"] = Planted.Trouble,
        ["short"] = Planted.ShortOval, ["oval"] = Planted.ShortOval,
    };

    /// <summary>Where the sectors of the track begin: the old recordings do not hold them, and without them he knows none.</summary>
    public static float[] SectorStarts { get; set; } = [];

    public static int Run(string[] races, string scene, double minutes, string level, string language, string character, string place, float delay, bool held, string session, bool numbers, bool why, bool corners, bool cars, int seed, int player, string habit, bool coach)
    {
        var settings = new AppSettings();
        (settings.Engineer.TalkLevel, settings.Engineer.Language, settings.Engineer.Character) = (Enum.Parse<TalkLevel>(level, true), language, Enum.Parse<Character>(character, true));
        (settings.Engineer.SpeakPlace, settings.Engineer.SpeakDelay) = (Enum.Parse<SpeakPlace>(place, true), delay);
        var (line, crew, now) = (new StageLine(), new Crew(), 0.0);
        using var pits = new PitDesk(crew, () => now);
        var director = new Director(line, pits, () => settings) { CanThink = true };
        var show = new Show(director, line, held, numbers, why, corners)
        {
            Before = race =>
            {
                now = race.Now;
                pits.Watch(race);
            },
        };
        Log.Failed += error => Console.WriteLine($"FAULT {error}");
        // The games name what is driven. For another kind of session the sign on the door is changed, which is all the engineer goes by.
        var kind = session.Length > 0 ? Enum.Parse<SessionKind>(session, true) : SessionKind.Unknown;
        if (races.Length == 0)
        {
            var script = scene is "trouble" or "short" ? Scenes[scene] : Scenes[scene] with { RaceSeconds = (float)(minutes * 60) };
            if (seed >= 0) script = script with { Seed = seed };
            if (player >= 0) script = script with { Player = player };
            if (habit.Split(',') is [var what, var at, var strength, var from, var until]) script = script with { Plants = [.. script.Plants, new Plant(Enum.Parse<PlantKind>(what, true), float.Parse(from), float.Parse(until), script.Player, float.Parse(at), 0.02f, float.Parse(strength))] };
            // Only iRacing takes orders for the pit stop.
            crew.Supported = script.Sim == Sim.IRacing;
            var (simulator, frame, race) = (new RaceSimulator(script), new Frame(), new RaceState(NoKnowledge.Instance));
            if (coach) show.Coach = simulator.Track.LapOf(simulator.ClassOf(script.Player));
            simulator.RunUntil(script.Formation + script.RaceSeconds + 150, scene == "trouble" ? 0.1 : 0.05, frame, _ =>
            {
                if (scene is "short" or "oval") Planted.Apart(frame, simulator.Info);
                show.Step(race, frame, show.As(kind, simulator.Info));
            });
        }
        else if (races[0].EndsWith(".wsr", StringComparison.Ordinal))
        {
            using var replay = new ReplayReader(races[0]);
            replay.Feed(new RaceState(replay.Knowledge), new Frame(), each: show.After);
        }
        else if (races[0].EndsWith(".ibt", StringComparison.Ordinal) && cars) show.Race(races[0], kind);
        else if (races[0].EndsWith(".ibt", StringComparison.Ordinal)) show.Drive(races, kind == SessionKind.Unknown ? SessionKind.Practice : kind);
        else show.Play(races, minutes * 60, kind);
        show.Print();
        return 0;
    }

    /// <summary>A crew that waits for orders. The driver never presses, so none is ever sent.</summary>
    private sealed class Crew : IPitCommands
    {
        public bool Supported { get; set; } = true;

        public Task<PitOrderResult> SendAsync(PitOrder order, CancellationToken stop) => Task.FromResult(PitOrderResult.Done);
    }

    /// <param name="numbers">Also what he knew about the fuel and the end of the race at the beginning of every lap: was he right?</param>
    /// <param name="why">Also every new reason that lets a remark wait.</param>
    /// <param name="corners">Also what every lap has lost in which corner, as the app has measured it: what he could have said.</param>
    private sealed class Show(Director director, StageLine line, bool held, bool numbers, bool why, bool corners)
    {
        private readonly List<string> _lines = [];
        private readonly HashSet<Remark> _known = [];
        private readonly Dictionary<Remark, string> _open = [];
        /// <summary>Everything he said without being asked, and on which lap.</summary>
        private readonly List<(int Lap, string Call, string Text, double From, double Until)> _said = [];
        /// <summary>His own best lap becomes the target by itself, as in the app.</summary>
        private readonly TargetShelf _shelf = new(NoKnowledge.Instance, NoCars.Instance, RunAtOnce.Instance, Path.GetTempPath());
        private int _heard, _overBraking, _overFoot;
        private double _raced, _driven, _last = double.NaN, _silentSince = double.NaN;
        private (double Seconds, int Lap) _silence;
        private int _laps;
        private string _from = "";
        private byte _load;
        /// <summary>Seconds with his foot on the brake while he heard this: what the app makes of a place is one thing, what he really does another.</summary>
        private double _foot;
        private (SessionKind Kind, RaceInfo Seen, RaceInfo Shown) _sign;
        private TargetLosses _lost = TargetLosses.None;

        /// <summary>The same session under another name.</summary>
        public RaceInfo As(SessionKind kind, RaceInfo info)
        {
            if (kind == SessionKind.Unknown || info.Sessions.All(one => one.Kind == kind)) return info;
            if (!ReferenceEquals(_sign.Seen, info)) _sign = (kind, info, info with { Sessions = [.. info.Sessions.Select(one => one with { Kind = kind })] });
            return _sign.Shown;
        }

        public Action<RaceState>? Before { get; init; }
        /// <summary>The lap he drives against, null = his own best one.</summary>
        public TargetLap? Coach { get; set; }

        public void Step(RaceState race, Frame frame, RaceInfo info)
        {
            race.Update(frame, info);
            After(race);
        }

        public void After(RaceState race)
        {
            line.Step(race.Now);
            Before?.Invoke(race);
            if (Coach is null) _shelf.Follow(race);
            else race.Target.Choose(Coach);
            var silent = line.State != LineState.Speaking;
            director.Watch(race);
            if (silent && line.State == LineState.Speaking) (_from, _load, _foot) = (Place(race), 0, 0);
            var drives = race.Me >= 0 && race.Frame.Player.Driving && !race.Frame.PlayerCar.OnPitRoad && !race.Finish.Finished && race.Session.Phase == SessionPhase.Racing && race.Frame.Player.Speed > 10;
            if (line.State == LineState.Speaking && drives) _load = Math.Max(_load, race.Track.Load);
            if (line.State == LineState.Speaking && drives && race.Frame.Player.Brake > 0.1f && race.Now - _last is > 0 and < 1) _foot += race.Now - _last;
            if (drives && race.Now - _last is > 0 and < 5) _driven += race.Now - _last;
            if (!drives || line.State == LineState.Speaking || double.IsNaN(_silentSince)) _silentSince = race.Now;
            else if (race.Now - _silentSince > _silence.Seconds) _silence = (race.Now - _silentSince, race.Frame.PlayerCar.Lap);
            if (race.Session is { IsRace: true, Phase: SessionPhase.Racing } && race.Now - _last is > 0 and < 5) _raced += race.Now - _last;
            _last = race.Now;
            if (race.Me >= 0 && race.Frame.PlayerCar.LapsCompleted > _laps)
            {
                _laps = race.Frame.PlayerCar.LapsCompleted;
                var (fuel, finish, plan) = (race.Fuel, race.Finish, race.Strategy.Plan);
                if (numbers) Tell(race, race.Now, "", "", $"{fuel.Level:0.0} L, {fuel.PerLap:0.00} a lap, lasts {fuel.LapsLeft:0.0}, margin {fuel.Margin:0.0}; race {finish.LapsTotal} laps, at most {finish.LapsTotalSafe}, sure {finish.Certainty:0.00}; stops {(plan is null ? "?" : string.Join(", ", plan.Stops.Select(stop => stop.Lap)))}");
            }
            if (corners && !ReferenceEquals(race.Target.Newest, _lost)) TellCorners(race, _lost = race.Target.Newest);
            for (; _heard < line.Heard.Count; _heard++)
            {
                var (from, until, text, call) = line.Heard[_heard];
                if (Phrases.Calls.Contains(call.Name) && !call.Name.StartsWith("answer.", StringComparison.Ordinal)) _said.Add((race.Me >= 0 ? race.Frame.PlayerCar.Lap : 0, call.Name, text, from, until));
                if (_load >= 3 && call.Line!.Urgency > 0) _overBraking++;
                if (_foot > Tap && call.Line!.Urgency > 0) _overFoot++;
                Tell(race, from, "SAID", call.Name, $"\"{text}\"  {until - from:0.0} s from {_from}, load up to {_load}{(_foot > Tap ? $", BRAKES for {_foot:0.0} s" : "")}, room {(call.Room > 99 ? "--" : call.Room.ToString("0.0"))}{(call.Car >= 0 ? $", car #{race.Info.Driver(call.Car)?.CarNumber}" : "")}");
            }
            if (!held) return;
            foreach (var remark in director.Calls.All)
                if (_known.Add(remark)) _open[remark] = "";
            foreach (var remark in why ? _open.Keys.ToList() : [])
            {
                if (remark.Fate != Fate.Waits || remark.Why == _open[remark]) continue;
                _open[remark] = remark.Why;
                Tell(race, race.Now, "waits", remark.Call, $"{remark.Why}; load {race.Track.Load}");
            }
            foreach (var remark in _open.Keys.Where(remark => remark.Fate is Fate.HeldBack or Fate.Said or Fate.CutOff).ToList())
            {
                _open.Remove(remark);
                if (remark.Fate != Fate.Said) Tell(race, remark.Clock, remark.Fate == Fate.CutOff ? "cut" : "held", remark.Call, $"{remark.Why}, after {race.Now - remark.Clock:0} s{(remark.Text.Length > 0 ? $": \"{remark.Text}\"" : "")}");
            }
        }

        private void TellCorners(RaceState race, TargetLosses lost)
        {
            const float noticed = 0.05f;
            var lap = race.Laps[race.Me].All is [.., var last] ? last : default;
            Tell(race, race.Now, "lap", $"{lap.Time:0.00}", $"{lap.Marks}; " + string.Join("; ", lost.Corners.Where(loss => loss.Now >= noticed || loss.Corner.Worth >= noticed).OrderByDescending(loss => loss.Now).Select(loss =>
                $"corner {loss.Corner.Corner.Number}{(race.Track.PlaceOfCorner(loss.Corner.Corner.Number).HasName() ? "" : " without a name")} ({loss.Corner.From * 100:0.0}-{loss.Corner.Until * 100:0.0}%) {loss.Now:0.00}{(loss.Spoiled ? " wide" : loss.IsSlip ? " slip" : "")}, lately {loss.Corner.Worth:0.00} {loss.Corner.Cause}, brake {loss.Corner.BrakesLater:0}, middle {loss.Corner.SlowestFaster:0.0}, throttle {loss.Corner.ThrottleEarlier:0}, lift {loss.Corner.LiftsLater:0}, of {loss.Against.Time:0.00}")));
        }

        private const int SoonAgain = 10;
        /// <summary>Seconds.</summary>
        private const double Pause = 6, Tap = 0.2;

        private void Tell(RaceState race, double at, string what, string call, string text)
        {
            var car = race.Me >= 0 ? race.Frame.PlayerCar : default;
            _lines.Add($"{TimeSpan.FromSeconds(Math.Max(0, race.Session.IsRace && !double.IsNaN(race.Session.GreenAt) ? race.Frame.SessionTime - race.Session.GreenAt - (race.Now - at) : at)):h\\:mm\\:ss}  L{car.Lap,-3} P{car.ClassPosition,-3}{Place(race),-10} {what,-5}{call,-20}{text}");
        }

        private static string Place(RaceState race)
        {
            var fraction = race.Me >= 0 ? race.Frame.PlayerCar.LapFraction : float.NaN;
            var where = race.Track.PlaceAt(fraction);
            return where.Kind switch { PlaceKind.Turn => $"T{where.Turn}", PlaceKind.StraightAfterTurn => $"after T{where.Turn}", _ => $"{fraction * 100:0}%" };
        }

        /// <summary>The recordings of the old app hold two readings per second and no pedals: the car's speed tells when the driver brakes.</summary>
        public void Play(string[] files, double seconds, SessionKind kind)
        {
            var race = new RaceState(NoKnowledge.Instance);
            var steps = new SmoothTape(files, seconds);
            var known = (Seen: RaceInfo.Empty, Shown: RaceInfo.Empty);
            // steps.Play((frame, info) => Step(race, frame, As(kind, info)));  // 261226-201731 CLA
            steps.Play((frame, info) =>  // 261226-201731 CLA
            {
                if (SectorStarts.Length > 0 && !ReferenceEquals(known.Seen, info)) known = (info, info with { Track = info.Track with { SectorStarts = SectorStarts } });
                Step(race, frame, As(kind, SectorStarts.Length > 0 ? known.Shown : info));
            });
        }

        /// <summary>The same with everybody else on the road, when the file holds them.</summary>
        public void Race(string file, SessionKind kind)
        {
            var race = new RaceState(NoKnowledge.Instance);
            TelemetryGame.Play(file, (frame, info) => Step(race, frame, As(kind, info)));
        }

        /// <summary>Telemetry of iRacing, sixty readings per second with everything his hands and feet did, and nobody else on the road. Several files are one drive.</summary>
        public void Drive(string[] files, SessionKind kind)
        {
            var race = new RaceState(NoKnowledge.Instance);
            var (clock, laps) = (0.0, 0);
            foreach (var file in files)
            {
                var (before, begun) = (laps, false);
                TelemetryTape.Play(file, 1, clock, (frame, info) =>
                {
                    ref var car = ref frame.Cars[0];
                    if (!begun) (begun, before) = (true, laps - car.LapsCompleted);
                    (frame.SessionTime, car.SeenAt, car.LapsCompleted, car.Lap) = (frame.Clock, frame.Clock, car.LapsCompleted + before, car.Lap + before);
                    (clock, laps) = (frame.Clock, car.LapsCompleted);
                    Step(race, frame, As(kind, info));
                });
                clock += 1;
            }
        }

        public void Print()
        {
            foreach (var text in _lines) Console.WriteLine(text);
            var said = director.Calls.All.Where(remark => remark.Fate == Fate.Said).ToList();
            var judged = director.Calls.All.Where(remark => remark.Right is not null).ToList();
            Console.WriteLine();
            Console.WriteLine($"{said.Count} calls of his own in {_raced / 60:0} minutes of racing, {_laps} laps: {said.Count / Math.Max(1.0, _laps):0.00} per lap{(_raced > 0 ? $", {said.Count * 3600 / _raced:0} per hour" : "")}; {director.Calls.All.Count(remark => remark.Fate == Fate.HeldBack)} held back");
            var tips = said.Count(remark => remark.Kind == "coaching");
            var again = _said.Where((one, i) => _said.Take(i).Any(before => before.Text == one.Text && one.Lap - before.Lap <= SoonAgain)).ToList();
            Console.WriteLine($"tips: {tips} of {said.Count} ({(said.Count == 0 ? 0 : tips * 100 / said.Count)} %); the same words again within {SoonAgain} laps: {again.Count}{(again.Count > 0 ? $" ({string.Join(", ", again.GroupBy(one => one.Call).Select(call => $"{call.Key} {call.Count()}"))})" : "")}");
            var close = _said.Zip(_said.Skip(1)).Where(two => two.Second.From - two.First.Until < Pause).ToList();
            Console.WriteLine($"less than {Pause} s after another one: {close.Count}{(close.Count > 0 ? $" ({string.Join(", ", close.Select(two => $"{two.Second.Call} after {two.First.Call}"))})" : "")}");
            Console.WriteLine($"over a braking zone: {_overBraking}, with his foot on the brake: {_overFoot}; he talks {_said.Sum(one => one.Until - one.From) / Math.Max(1, _driven) * 100:0} % of the time; longest silence {_silence.Seconds:0} s, on lap {_silence.Lap}");
            Console.WriteLine("by kind: " + string.Join(", ", said.GroupBy(remark => remark.Kind).OrderByDescending(kind => kind.Count()).Select(kind => $"{kind.Key} {kind.Count()}")));
            Console.WriteLine($"forecasts: {judged.Count} checked, {judged.Count(remark => remark.Right == true)} right" + string.Concat(judged.Where(remark => remark.Right == false).Select(remark => $"; wrong: {remark.Call} on lap {remark.Lap}, {remark.Off}")));
        }
    }
}
