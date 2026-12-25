using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Tests;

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
        ["busy"] = DemoScript.Busy,
        ["gt3"] = DemoScript.Busy with { Player = 45, Seed = 31 },
        ["drying"] = DemoScript.Drying with { Field = DemoScript.Busy.Field },
        ["rain"] = DemoScript.RainBegins with { Field = DemoScript.Busy.Field },
        ["trouble"] = Planted.Trouble,
        ["short"] = Planted.ShortOval, ["oval"] = Planted.ShortOval,
    };

    public static int Run(string[] races, string scene, double minutes, string level, string language, string character, string place, float delay, bool held, string session, bool numbers, bool why, int seed, int player)
    {
        var settings = new AppSettings();
        (settings.Engineer.TalkLevel, settings.Engineer.Language, settings.Engineer.Character) = (Enum.Parse<TalkLevel>(level, true), language, Enum.Parse<Character>(character, true));
        (settings.Engineer.SpeakPlace, settings.Engineer.SpeakDelay) = (Enum.Parse<SpeakPlace>(place, true), delay);
        var (line, crew, now) = (new StageLine(), new Crew(), 0.0);
        using var pits = new PitDesk(crew, () => now);
        var director = new Director(line, pits, () => settings) { CanThink = true };
        var show = new Show(director, line, held, numbers, why)
        {
            Before = race =>
            {
                now = race.Now;
                pits.Watch(race);
            },
        };
        Log.Failed += error => Console.WriteLine($"FAULT {error}");
        if (races.Length == 0)
        {
            var script = scene is "trouble" or "short" ? Scenes[scene] : Scenes[scene] with { RaceSeconds = (float)(minutes * 60) };
            if (seed >= 0) script = script with { Seed = seed };
            if (player >= 0) script = script with { Player = player };
            // Only iRacing takes orders for the pit stop.
            crew.Supported = script.Sim == Sim.IRacing;
            var (simulator, frame, race) = (new RaceSimulator(script), new Frame(), new RaceState(NoKnowledge.Instance));
            // The simulator knows only races. For the others the sign on the door is changed, which is all the engineer goes by.
            var kind = Enum.Parse<SessionKind>(session, true);
            var (info, seen) = (simulator.Info, simulator.Info);
            simulator.RunUntil(script.Formation + script.RaceSeconds + 150, scene == "trouble" ? 0.1 : 0.05, frame, _ =>
            {
                if (kind != SessionKind.Race && (seen != simulator.Info || info == simulator.Info)) (seen, info) = (simulator.Info, simulator.Info with { Sessions = [simulator.Info.Sessions[0] with { Kind = kind }] });
                if (scene is "short" or "oval") Planted.Apart(frame, simulator.Info);
                show.Step(race, frame, kind == SessionKind.Race ? simulator.Info : info);
            });
        }
        else if (races[0].EndsWith(".wsr", StringComparison.Ordinal))
        {
            using var replay = new ReplayReader(races[0]);
            replay.Feed(new RaceState(replay.Knowledge), new Frame(), each: show.After);
        }
        else show.Play(races, minutes * 60);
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
    private sealed class Show(Director director, StageLine line, bool held, bool numbers, bool why)
    {
        private readonly List<string> _lines = [];
        private readonly HashSet<Remark> _known = [];
        private readonly Dictionary<Remark, string> _open = [];
        private int _heard;
        private double _raced, _last = double.NaN;
        private int _laps;
        private string _from = "";
        private byte _load;

        public Action<RaceState>? Before { get; init; }

        public void Step(RaceState race, Frame frame, RaceInfo info)
        {
            race.Update(frame, info);
            After(race);
        }

        public void After(RaceState race)
        {
            line.Step(race.Now);
            Before?.Invoke(race);
            var silent = line.State != LineState.Speaking;
            director.Watch(race);
            if (silent && line.State == LineState.Speaking) (_from, _load) = (Place(race), 0);
            if (line.State == LineState.Speaking) _load = Math.Max(_load, race.Track.Load);
            if (race.Session is { IsRace: true, Phase: SessionPhase.Racing } && race.Now - _last is > 0 and < 5) _raced += race.Now - _last;
            _last = race.Now;
            if (race.Me >= 0 && race.Frame.PlayerCar.LapsCompleted > _laps)
            {
                _laps = race.Frame.PlayerCar.LapsCompleted;
                var (fuel, finish, plan) = (race.Fuel, race.Finish, race.Strategy.Plan);
                if (numbers) Tell(race, race.Now, "", "", $"{fuel.Level:0.0} L, {fuel.PerLap:0.00} a lap, lasts {fuel.LapsLeft:0.0}, margin {fuel.Margin:0.0}; race {finish.LapsTotal} laps, at most {finish.LapsTotalSafe}, sure {finish.Certainty:0.00}; stops {(plan is null ? "?" : string.Join(", ", plan.Stops.Select(stop => stop.Lap)))}");
            }
            for (; _heard < line.Heard.Count; _heard++)
            {
                var (from, until, text, call) = line.Heard[_heard];
                Tell(race, from, "SAID", call.Name, $"\"{text}\"  {until - from:0.0} s from {_from}, load up to {_load}, room {(call.Room > 99 ? "--" : call.Room.ToString("0.0"))}{(call.Car >= 0 ? $", car #{race.Info.Driver(call.Car)?.CarNumber}" : "")}");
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
        public void Play(string[] files, double seconds)
        {
            var race = new RaceState(NoKnowledge.Instance);
            var steps = new SmoothTape(files, seconds);
            steps.Play((frame, info) => Step(race, frame, info));
        }

        public void Print()
        {
            foreach (var text in _lines) Console.WriteLine(text);
            var said = director.Calls.All.Where(remark => remark.Fate == Fate.Said).ToList();
            var judged = director.Calls.All.Where(remark => remark.Right is not null).ToList();
            Console.WriteLine();
            Console.WriteLine($"{said.Count} calls of his own in {_raced / 60:0} minutes of racing, {_laps} laps: {said.Count / Math.Max(1.0, _laps):0.00} per lap{(_raced > 0 ? $", {said.Count * 3600 / _raced:0} per hour" : "")}; {director.Calls.All.Count(remark => remark.Fate == Fate.HeldBack)} held back");
            Console.WriteLine("by kind: " + string.Join(", ", said.GroupBy(remark => remark.Kind).OrderByDescending(kind => kind.Count()).Select(kind => $"{kind.Key} {kind.Count()}")));
            Console.WriteLine($"forecasts: {judged.Count} checked, {judged.Count(remark => remark.Right == true)} right" + string.Concat(judged.Where(remark => remark.Right == false).Select(remark => $"; wrong: {remark.Call} on lap {remark.Lap}, {remark.Off}")));
        }
    }
}
