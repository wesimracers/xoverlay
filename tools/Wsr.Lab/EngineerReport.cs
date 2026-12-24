using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Tests;

namespace Wsr.Lab;

/// <summary>
/// Plays a simulated race or a recording and prints everything the engineer says on his own, when and where, and what he keeps
/// to himself and why. For reading like a driver: is every line worth hearing, right, short, and at the right place?
/// </summary>
internal static class EngineerReport
{
    /// <summary>Races to choose from. "trouble" has one of everything that can go wrong.</summary>
    private static readonly Dictionary<string, DemoScript> Scenes = new()
    {
        ["iracing"] = DemoScript.Dry with { Incidents = [new(700, 1, IncidentCause.OffTrack)] },
        ["lmu"] = DemoScript.Dry with { Sim = Sim.LeMansUltimate, Player = 13 },
        ["busy"] = DemoScript.Busy,
        ["gt3"] = DemoScript.Busy with { Player = 45, Seed = 31 },
        ["drying"] = DemoScript.Drying with { Field = DemoScript.Busy.Field },
        ["rain"] = DemoScript.RainBegins with { Field = DemoScript.Busy.Field },
        ["trouble"] = DemoScript.Busy with
        {
            Player = 9, Seed = 41, Incidents = [new(500, 4, IncidentCause.CarContact), new(900, 4, IncidentCause.LossOfControl), new(1500, 4, IncidentCause.CarContact), new(2300, 2, IncidentCause.OffTrack)],
            Plants =
            [
                new(PlantKind.SlowPlace, 1300, 1900, Place: 0.55f, Length: 0.08f, Strength: 0.12f), new(PlantKind.OffTrack, 100, 3600, Place: 0.33f, Strength: 0.01f), new(PlantKind.OffTrack, 100, 3600, Place: 0.88f, Strength: 0.012f),
                new(PlantKind.LateLaunch, 0, 3600, Car: 9, Strength: 8), new(PlantKind.SlowApproach, 0, 3600, Car: 9, Strength: 5), new(PlantKind.Penalty, 2500, 2560, Car: 9, Place: (float)PenaltyReason.PitSpeeding),
                new(PlantKind.RepairFlag, 2000, 2300, Car: 10, Strength: 20),
            ],
        },
    };

    public static int Run(string[] races, string scene, double minutes, string level, string language, string character, string place, float delay, bool held)
    {
        var settings = new AppSettings();
        (settings.Engineer.TalkLevel, settings.Engineer.Language, settings.Engineer.Character) = (Enum.Parse<TalkLevel>(level, true), language, Enum.Parse<Character>(character, true));
        (settings.Engineer.SpeakPlace, settings.Engineer.SpeakDelay) = (Enum.Parse<SpeakPlace>(place, true), delay);
        var (line, pits) = (new StageLine(), new StageDesk());
        var director = new Director(line, pits, () => settings) { CanThink = true };
        var show = new Show(director, line, held);
        if (races.Length == 0)
        {
            var script = Scenes[scene] with { RaceSeconds = (float)(minutes * 60) };
            var (simulator, frame, race) = (new RaceSimulator(script), new Frame(), new RaceState(NoKnowledge.Instance));
            simulator.RunUntil(script.Formation + script.RaceSeconds + 150, 1 / 20.0, frame, _ => show.Step(race, frame, simulator.Info));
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

    private sealed class Show(Director director, StageLine line, bool held)
    {
        private readonly List<string> _lines = [];
        private readonly Dictionary<Remark, string> _open = [];
        private int _seen, _heard;
        private double _raced, _last = double.NaN;
        private int _laps, _part = -1;
        private RaceState? _race;

        public void Step(RaceState race, Frame frame, RaceInfo info)
        {
            race.Update(frame, info);
            Planted.Strategy(race);
            After(race);
        }

        public void After(RaceState race)
        {
            _race = race;
            line.Step(race.Now);
            director.Watch(race);
            if (race.Session is { IsRace: true, Phase: SessionPhase.Racing } && race.Now - _last is > 0 and < 5) _raced += race.Now - _last;
            _last = race.Now;
            if (race.Me >= 0) _laps = Math.Max(_laps, race.Frame.PlayerCar.LapsCompleted);
            if (Environment.GetEnvironmentVariable("QUIET") is { } lap && race.Me >= 0 && race.Frame.PlayerCar.Lap == int.Parse(lap) && (int)(race.Frame.PlayerCar.LapFraction * 50) != _part)
            {
                _part = (int)(race.Frame.PlayerCar.LapFraction * 50);
                var track = race.Track;
                Console.WriteLine($"{race.Frame.PlayerCar.LapFraction * 100,5:0.0}% load {track.Load} zone {track.Zone,-9} speed {race.Frame.Player.Speed,5:0.0} since exit {track.SecondsSinceExit,5:0.0} to braking {track.SecondsToBraking,5:0.0} quiet 2 s {track.NextQuiet(2)} 3 s {track.NextQuiet(3)} 5 s {track.NextQuiet(5)}");
            }
            for (; _heard < line.Heard.Count; _heard++)
            {
                var (from, until, text, call) = line.Heard[_heard];
                Tell(race, from, "SAID", call.Name, $"\"{text}\"  {until - from:0.0} s, room {(call.Room > 99 ? "--" : call.Room.ToString("0.0"))}{(call.Car >= 0 ? $", car #{race.Info.Driver(call.Car)?.CarNumber}" : "")}");
            }
            if (!held) return;
            for (; _seen < director.Calls.All.Count; _seen++) _open[director.Calls.All[_seen]] = "";
            foreach (var remark in _open.Keys.Where(remark => remark.Fate is Fate.HeldBack or Fate.Said or Fate.CutOff).ToList())
            {
                _open.Remove(remark);
                if (remark.Fate != Fate.Said) Tell(race, remark.Clock, remark.Fate == Fate.CutOff ? "cut" : "held", remark.Call, $"{remark.Why}, after {race.Now - remark.Clock:0} s{(remark.Text.Length > 0 ? $": \"{remark.Text}\"" : "")}");
            }
        }

        private void Tell(RaceState race, double at, string what, string call, string text)
        {
            var car = race.Me >= 0 ? race.Frame.PlayerCar : default;
            var where = race.Track.PlaceAt(car.LapFraction);
            var place = where.Kind switch { PlaceKind.Turn => $"T{where.Turn}", PlaceKind.StraightAfterTurn => $"after T{where.Turn}", _ => $"{car.LapFraction * 100:0}%" };
            _lines.Add($"{TimeSpan.FromSeconds(Math.Max(0, race.Session.IsRace && !double.IsNaN(race.Session.GreenAt) ? race.Frame.SessionTime - race.Session.GreenAt - (race.Now - at) : at)):h\\:mm\\:ss}  L{car.Lap,-3} P{car.ClassPosition,-3}{place,-10} load {race.Track.Load}  {what,-5}{call,-20}{text}");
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
            Console.WriteLine($"{said.Count} calls of his own in {_raced / 60:0} minutes of racing, {_laps} laps: {said.Count / Math.Max(1.0, _laps):0.00} per lap, {said.Count * 3600 / Math.Max(1, _raced):0} per hour; {director.Calls.All.Count(remark => remark.Fate == Fate.HeldBack)} held back");
            Console.WriteLine("by kind: " + string.Join(", ", said.GroupBy(remark => remark.Kind).OrderByDescending(kind => kind.Count()).Select(kind => $"{kind.Key} {kind.Count()}")));
            Console.WriteLine($"forecasts: {judged.Count} checked, {judged.Count(remark => remark.Right == true)} right" + string.Concat(judged.Where(remark => remark.Right == false).Select(remark => $"; wrong: {remark.Call} on lap {remark.Lap}, {remark.Off}")));
            _ = _race;
        }
    }
}
