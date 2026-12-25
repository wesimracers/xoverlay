using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Lab;

/// <summary>
/// Plays a recorded race and compares what the app said about fuel, tyres and wet or dry with what happened afterwards.
/// Twice: as a stranger to track and car, and again with what the first time has taught it. With from=3000 the app joins the
/// race at that session time. Prints no names.
/// </summary>
internal static class FuelReport
{
    /// <param name="Used">Litres used until this moment.</param>
    private readonly record struct Claim(double Distance, float Level, float LapsLeft, int LapsKnown, float ToAdd, bool IsFullTank, float Used);

    public static int Run(string[] paths, double from)
    {
        var knowledge = new Notebook();
        foreach (var title in new[] { "first time on this track in this car", "the same race again, with what was learned" })
        {
            Console.WriteLine($"== {title}");
            Play(paths, from, knowledge);
        }
        return 0;
    }

    private static void Play(string[] paths, double from, Notebook knowledge)
    {
        var race = new RaceState(knowledge);
        var (claims, stops, tyres, said) = (new List<Claim>(), new List<string>(), new TyreWatch(), new WeatherWatch());
        var (track, next, wasIn, level, used) = ("", 0.0, false, float.NaN, 0f);
        foreach (var path in paths)
        {
            foreach (var (frame, info) in new OldRecording(path).Read())
            {
                // The last block of a recording can already name the next event.
                if (track.Length == 0) track = info.Track.Key;
                if (info.Track.Key != track) break;
                if (frame.SessionTime < from) continue;
                tyres.Before(race);
                race.Update(frame, info);
                if (race.Me < 0 || race.Session is not { IsRace: true, Racing: true }) continue;
                tyres.After(race);
                said.Look(race);
                var isIn = race.Pits[race.Me].InLane;
                if (isIn && !wasIn) stops.Add($"  into the pits on lap {frame.PlayerCar.Lap} with {race.Fuel.Level:F1} L: add {race.Fuel.ToAdd:F0} L{(race.Fuel.ToAddIsFullTank ? " (full, and one more stop)" : "")} for {race.Finish.LapsTotalSafe} laps");
                wasIn = isIn;
                // A tow brings the car a lap further without fuel: what is said to a driver outside of the car is not judged.
                if (!frame.Player.Driving || !frame.PlayerCar.InWorld || !race.Fuel.Available || race.Laps[race.Me].Finished) continue;
                if (race.Fuel.Level < level) used += level - race.Fuel.Level;
                level = race.Fuel.Level;
                if (frame.SessionTime < next) continue;
                next = frame.SessionTime + 2;
                claims.Add(new Claim(frame.PlayerCar.RaceDistance, level, race.Fuel.LapsLeft, race.Fuel.LapsKnown, race.Fuel.ToAdd, race.Fuel.ToAddIsFullTank, used));
            }
        }
        PrintFuel(race, claims);
        foreach (var stop in stops) Console.WriteLine(stop);
        if (race.Laps[race.Me].Finished) PrintRefill(race, claims, used);
        tyres.Print(race);
        said.Print();
        race.End();
    }

    /// <summary>
    /// The truth about "laps left" is how far the car got until the next fill, and for the rest that was still in the tank
    /// then, what the last three laps of the stint used.
    /// </summary>
    private static void PrintFuel(RaceState race, List<Claim> claims)
    {
        var errors = new List<(float Left, float Error, bool Estimated)>();
        for (var from = 0; from < claims.Count;)
        {
            var to = from;
            while (to + 1 < claims.Count && claims[to + 1].Level < claims[to].Level + 0.3f) to++;
            var end = claims[to];
            var before = claims[from..(to + 1)].LastOrDefault(claim => claim.Distance < end.Distance - 3);
            var perLap = before.Level > 0 ? (before.Level - end.Level) / (end.Distance - before.Distance) : double.NaN;
            for (var i = from; i <= to && perLap > 0; i++)
            {
                var truth = end.Distance - claims[i].Distance + ((end.Level - race.Settings.FuelReserve) / perLap);
                if (truth > 0 && claims[i].LapsLeft >= 0) errors.Add(((float)truth, (float)(claims[i].LapsLeft - truth), claims[i].LapsKnown == 0));
            }
            from = to + 1;
        }
        Console.WriteLine($"fuel: {race.Fuel.PerLap:F2} L per lap at the end, spread {race.Fuel.Noise:F2}, {race.Fuel.Used:F1} L used");
        foreach (var (low, high) in new[] { (0f, 2f), (2f, 5f), (5f, 10f), (10f, 20f), (20f, 40f) })
        {
            var band = errors.Where(error => error.Left >= low && error.Left < high).ToList();
            if (band.Count == 0) continue;
            var sizes = band.Select(error => MathF.Abs(error.Error)).Order().ToList();
            Console.WriteLine($"  {low,2:F0} to {high,2:F0} laps left: typical error {sizes[sizes.Count / 2]:F2} laps, 9 of 10 within {sizes[sizes.Count * 9 / 10]:F2}, worst {sizes[^1]:F2}; {band.Count(error => error.Error > 0.25f) * 100 / band.Count}% promised a quarter of a lap too much");
        }
        var early = errors.Where(error => error.Estimated).Select(error => MathF.Abs(error.Error) / error.Left).Order().ToList();
        if (early.Count > 0) Console.WriteLine($"  before the first own lap: typical error {early[early.Count / 2] * 100:F1}% of what was left");
    }

    /// <summary>
    /// What really had to be added after each moment to reach the flag with the reserve, against what the app said. It plans
    /// for the latest flag that is still likely, so one lap too much is no fault.
    /// </summary>
    private static void PrintRefill(RaceState race, List<Claim> claims, float used)
    {
        Console.WriteLine($"  at the flag after {race.Laps[race.Me].All.Length} laps: {race.Laps[race.Me].All[^1].FuelLeft:F1} L left");
        var over = claims.Where(claim => claim is { ToAdd: >= 0, IsFullTank: false }).Select(claim => claim.ToAdd - Math.Max(0, used - claim.Used + race.Settings.FuelReserve - claim.Level)).Order().ToList();
        if (over.Count > 0) Console.WriteLine($"  refill for the flag against what was really needed, while one stop was enough: {over[over.Count / 2]:+0.0;-0.0} L typically, 8 of 10 moments {over[over.Count / 10]:+0.0;-0.0} to {over[over.Count * 9 / 10]:+0.0;-0.0} L, from {over[0]:+0.0;-0.0} to {over[^1]:+0.0;-0.0} L");
    }

    /// <summary>What we thought the tread was, at the moment the crew measured it.</summary>
    private sealed class TyreWatch
    {
        private readonly Reading[] _thought = new Reading[PlayerSample.Wheels];
        private readonly List<string> _lines = [];
        private double _readAt = double.NaN;
        private int _wrongMarks;

        public void Before(RaceState race)
        {
            for (var wheel = 0; wheel < _thought.Length; wheel++) _thought[wheel] = race.Tyres.Tread((Wheel)wheel);
        }

        public void After(RaceState race)
        {
            var now = race.Tyres.Tread(Wheel.LeftFront);
            if (now.Trust == Trust.Measured && now.AgeSeconds == 0 && race.Now != _readAt && _thought[0].AgeSeconds > 60)
            {
                _readAt = race.Now;
                _lines.Add($"  measured after {race.Laps[race.Me].All.Length} laps: "
                    + string.Join(", ", Enumerable.Range(0, _thought.Length).Select(wheel => $"{(Wheel)wheel} {race.Tyres.Tread((Wheel)wheel).Value * 100:F0}% (thought {_thought[wheel].Value * 100:F0}%, {_thought[wheel].Trust})")));
            }
            if (race.Frame.SessionTime % 60 > 0.6) return;
            for (var car = 0; car < race.Frame.CarCount; car++)
                if (race.Frame.Cars[car] is { InWorld: true, Tyre: not TyreMark.Unknown } sample && race.Tyres.Mark(car) != sample.Tyre) _wrongMarks++;
        }

        public void Print(RaceState race)
        {
            Console.WriteLine("tyres:");
            foreach (var line in _lines) Console.WriteLine(line);
            Console.WriteLine($"  now {race.Tyres.Laps} laps old, good for {race.Tyres.LapsLeft.Value:F0} more, fade {race.Tyres.Fade.Value:F3} s per lap ({race.Tyres.Fade.Trust}); the game's compound number was not believed for {_wrongMarks} car minutes");
        }
    }

    private sealed class WeatherWatch
    {
        private readonly List<string> _lines = [];
        private (bool Active, TyreKind Better, Trust Trust, TrackTrend Track) _last;
        private double _next;

        public void Look(RaceState race)
        {
            if (race.Now >= _next)
            {
                _next = race.Now + 300;
                var damp = Enumerable.Range(0, FieldScout.Parts).Where(race.Weather.IsDamp).Select(part => $"{part * 100 / FieldScout.Parts}%").ToList();
                if (damp.Count > 0) _lines.Add($"  {race.Frame.SessionTime,6:F0} s: dry tyres lose most at {string.Join(", ", damp)} of the lap");
            }
            var (crossover, track) = (race.Weather.Crossover, race.Weather.Track);
            var now = (crossover.Active, crossover.Better, crossover.Trust, track);
            if (now == _last) return;
            _last = now;
            _lines.Add($"  {race.Frame.SessionTime,6:F0} s lap {race.Frame.PlayerCar.Lap,3}: track {track}, question {(crossover.Active ? "open" : "closed")}, better {crossover.Better} ({crossover.Trust}), {crossover.Gain:F1} s a lap, {crossover.GainTrend:+0.0;-0.0} per lap, {crossover.Cars} cars {crossover.Laps} laps, own {race.Tyres.Kind(race.Me)}");
        }

        public void Print()
        {
            Console.WriteLine("wet or dry:");
            foreach (var line in _lines) Console.WriteLine(line);
        }
    }

    /// <summary>Keeps documents in memory between the two runs.</summary>
    private sealed class Notebook : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, KnowledgeDocument> _notes = [];

        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _notes.GetValueOrDefault(key) as T;

        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => _notes[key] = document;
    }
}
