using System.Diagnostics;
using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Lab;

/// <summary>
/// Drives a race twice: once without a break, and once with an app that falls over again and again and is started a while
/// later. Prints what the second one does not know in the end. Then a replay jumps about in the race, and what is shown is
/// compared with what was shown then. The race is an old recording or an invented one. Prints no names.
/// </summary>
internal static class ComebackReport
{
    /// <param name="sources">Old recordings, one after the other, or "demo" with its length in seconds.</param>
    /// <param name="falls">Seconds after the first frame at which the app falls over.</param>
    /// <param name="away">Seconds until it is started again.</param>
    /// <param name="named">The game gives its sessions a name, as iRacing does.</param>
    public static int Run(string[] sources, double[] falls, double away, bool named)
    {
        var folder = Directory.CreateTempSubdirectory("wsr-comeback").FullName;
        using var whole = new App(Path.Combine(folder, "whole"), named);
        var again = new App(Path.Combine(folder, "again"), named);
        var (shown, first, back, next) = (new List<(double Time, string Session, string Text)>(), double.NaN, double.NaN, 0);
        var (since, look, gaps, off, unknown, worst) = (double.NaN, 0.0, 0, 0, 0, "");
        foreach (var (frame, info) in sources is ["demo", var seconds] ? Invented(double.Parse(seconds)) : sources.SelectMany(source => new OldRecording(source).Read()))
        {
            if (double.IsNaN(first)) first = frame.Clock;
            var gone = frame.Clock - first;
            whole.Take(frame, info);
            if (next < falls.Length && gone >= falls[next])
            {
                again.Dispose();
                back = falls[next++] + away;
            }
            if (gone >= back)
            {
                again = new App(Path.Combine(folder, "again"), named);
                again.Take(frame, info);
                Console.WriteLine($"{TimeSpan.FromSeconds(gone):h\\:mm\\:ss}: {(again.Memory.Comeback.Note is { Length: > 0 } note ? note : "Nothing to take up.")} {again.Took:F0} ms in {again.Slices} slices, the longest {again.Longest:F0} ms");
                (back, since) = (double.NaN, gone);
            }
            else if (double.IsNaN(back)) again.Take(frame, info);
            // The first minute after a return is the hardest: once a second everything that both can say.
            if (double.IsNaN(back) && gone - since is > 1 and < 60 && gone >= look)
            {
                look = gone + 1;
                foreach (var table in whole.Race.Standings.Classes)
                    foreach (var row in table.Rows)
                    {
                        if (float.IsNaN(row.GapToLeader) || !again.Race.Standings.TryRow(row.Car, out var other)) continue;
                        gaps++;
                        if (float.IsNaN(other.GapToLeader)) unknown++;
                        else if (MathF.Abs(row.GapToLeader - other.GapToLeader) > 2 + (row.GapToLeader * 0.1f))
                        {
                            off++;
                            worst = $", for example {gone - since:F0} s after a return car {row.Car}: {row.GapToLeader:F1} is {other.GapToLeader:F1}";
                        }
                    }
            }
            if (shown.Count == 0 || frame.SessionTime > shown[^1].Time + 47 || frame.SessionTime < shown[^1].Time) shown.Add((frame.SessionTime, again.KeyOf(info, frame), Told(whole.Race)));
        }
        if (gaps > 0) Console.WriteLine($"in the first minute after a return {off} of {gaps} gaps are off, {unknown} unknown{worst}");
        Compare(whole.Race, again.Race);
        if (named) JumpAbout(whole.Memory.Recorder, shown);
        again.Dispose();
        whole.Dispose();
        Directory.Delete(folder, recursive: true);
        return 0;
    }

    private static IEnumerable<(Frame, RaceInfo)> Invented(double seconds)
    {
        var (race, frame) = (new RaceSimulator(DemoScript.Busy), new Frame());
        while (race.Time < seconds)
        {
            race.Step(1 / 60.0, frame);
            frame.Clock = frame.SessionTime;
            yield return (frame, race.Info);
        }
    }

    private static void Compare(RaceState whole, RaceState again)
    {
        var (laps, same, holes, stops, sameStops, unknown, stints, wrong) = (0, 0, 0, 0, 0, 0, 0, new List<string>());
        for (var car = 0; car < whole.Frame.CarCount; car++)
        {
            var known = again.Laps[car].All.ToArray().ToDictionary(lap => lap.Number);
            foreach (var lap in whole.Laps[car].All)
            {
                laps++;
                if (known.GetValueOrDefault(lap.Number) is not { Number: > 0 } other || (other.Marks & LapMarks.Incomplete) != 0 || (float.IsNaN(other.Time) && !float.IsNaN(lap.Time))) holes++;
                else if (lap.Time.Equals(other.Time) || MathF.Abs(lap.Time - other.Time) < 0.001f || (lap.Marks & LapMarks.Incomplete) != 0) same++;
                else wrong.Add($"car {car} lap {lap.Number}: {lap.Time:F3} ({lap.Marks}) is {other.Time:F3} ({other.Marks})");
            }
            stops += whole.Pits[car].Stops.Length;
            foreach (var stop in whole.Pits[car].Stops) sameStops += again.Pits[car].Stops.ToArray().Any(other => other.Lap == stop.Lap) ? 1 : 0;
            // Whoever stands in his box to the end has not finished his stop.
            if (whole.Pits[car].StintLaps < 0 || whole.Pits[car].InLane || again.Pits[car].InLane) continue;
            if (again.Pits[car].StintLaps < 0) unknown++;
            else if (again.Pits[car].StintLaps == whole.Pits[car].StintLaps) stints++;
            else wrong.Add($"car {car}: {whole.Pits[car].StintLaps} laps since the last stop are {again.Pits[car].StintLaps}. Stops {StopsOf(whole, car)} are {StopsOf(again, car)}");
        }
        Console.WriteLine($"{laps} laps: {same} the same, {holes} in a hole. {stops} stops: {sameStops} known. Stints: {stints} the same, {unknown} unknown.");
        Console.WriteLine($"fuel per lap {whole.Fuel.PerLap:F3} is {again.Fuel.PerLap:F3}, laps of the race {whole.Finish.LapsTotal} are {again.Finish.LapsTotal}, green flag at {whole.Session.GreenAt:F1} is {again.Session.GreenAt:F1}");
        var (table, other_) = (Standings(whole), Standings(again));
        var others = table.Split('\n').Zip(other_.Split('\n')).Where(pair => pair.First != pair.Second).ToList();
        Console.WriteLine(table == other_ ? "standings and gaps are the same" : $"standings: {others.Count} of {table.Split('\n').Length} lines differ\n  {string.Join("\n  ", others.Take(6).Select(pair => $"{pair.First}   is   {pair.Second}"))}");
        Console.WriteLine(wrong.Count == 0 ? "nothing is wrong" : $"WRONG: {wrong.Count}\n  {string.Join("\n  ", wrong.Take(12))}");
    }

    private static string StopsOf(RaceState race, int car) =>
        race.Pits[car].Stops.IsEmpty ? "none" : string.Join(", ", race.Pits[car].Stops.ToArray().Select(stop => $"at the end of lap {stop.Lap} ({stop.EnteredAt:F0} s, {stop.LaneSeconds:F0} s in the lane, {stop.StandSeconds:F0} s standing)"));

    private static string Standings(RaceState race)
    {
        var text = new StringBuilder();
        foreach (var table in race.Standings.Classes)
            foreach (var row in table.Rows) text.Append($"class {table.ClassId} place {row.ClassPosition}: car {row.Car} gap {row.GapToLeader:F1} {row.LapsDown} next {row.Interval:F1}\n");
        return text.ToString();
    }

    private static string Told(RaceState race)
    {
        var text = new StringBuilder(Standings(race));
        foreach (var row in race.Relative.Ahead) text.Append($"ahead {row.Car} {row.Interval:F1}\n");
        foreach (var row in race.Relative.Behind) text.Append($"behind {row.Car} {row.Interval:F1}\n");
        for (var car = 0; car < race.Frame.CarCount; car++) text.Append($"car {car}: last {race.Laps[car].Last:F2} best {race.Laps[car].Best:F2} stops {race.Pits[car].Count} stint {race.Pits[car].StintLaps}\n");
        return text.Append($"fuel {race.Fuel.Level:F1} per lap {race.Fuel.PerLap:F2} left {race.Fuel.LapsLeft:F1}\ndelta {race.Delta.Against(DeltaAgainst.SessionBest):F1}\npedals {race.Frame.Player.Throttle:F2} {race.Frame.Player.Brake:F2}").ToString();
    }

    private static void JumpAbout(Recorder recorder, List<(double Time, string Session, string Text)> shown)
    {
        recorder.HandOver();
        var (replay, random, lines, differ, times, examples, longest) = (new ReplayRace(recorder, RunAtOnce.Instance), new Random(5), 0, 0, new List<double>(), new List<string>(), 0.0);
        for (var i = 0; i < 25; i++)
        {
            var (time, session, text) = shown[random.Next(shown.Count)];
            var started = Stopwatch.GetTimestamp();
            // Two looks: the first one finds the file. A jump back waits until the picture rests.
            do
            {
                var step = Stopwatch.GetTimestamp();
                replay.Follow(new ReplayMoment(session, time, -1));
                longest = Math.Max(longest, Stopwatch.GetElapsedTime(step).TotalMilliseconds);
                if (!replay.HasWork) Thread.Sleep(10);
            }
            while (replay.HasWork || replay.Race is null || replay.Race.Frame.SessionTime > time + 0.5 || replay.Race.Frame.SessionTime < time - 1);
            times.Add(Stopwatch.GetElapsedTime(started).TotalSeconds);
            var pairs = text.Split('\n').Zip(Told(replay.Race).Split('\n')).ToList();
            var wrong = pairs.Where(pair => pair.First != pair.Second).ToList();
            (lines, differ) = (lines + pairs.Count, differ + wrong.Count);
            examples.AddRange(wrong.Select(pair => $"at {time:F1}: {pair.First}   is   {pair.Second}"));
        }
        times.Sort();
        Console.WriteLine($"25 jumps in the replay: caught up after {times[12]:F2} s, at most {times[^1]:F2} s, the longest step {longest:F0} ms. {differ} of {lines} lines on the screen are not what they were{(differ == 0 ? "" : $", for example\n  {string.Join("\n  ", examples.Take(40))}")}");
    }

    /// <summary>What the race loop of the app does with every frame.</summary>
    private sealed class App : TimeProvider, IGameReader
    {
        private readonly bool _named;
        private double _clock;
        private RaceInfo _facts = RaceInfo.Empty;

        public App(string folder, bool named)
        {
            _named = named;
            Memory = new RaceMemory(folder, RunAtOnce.Instance, this);
            Memory.Apply(new AppSettings());
            Race = new RaceState(Memory.Recorder.Listen(Memory.Knowledge));
        }

        public RaceMemory Memory { get; }
        public RaceState Race { get; }
        public int Slices { get; private set; }
        public double Took { get; private set; }
        public double Longest { get; private set; }

        public string KeyOf(RaceInfo info, Frame frame) => _named ? $"iracing-1-{info.Session(frame.SessionIndex)?.Kind}" : "";

        public void Take(Frame frame, RaceInfo info)
        {
            (Info, _clock) = (Named(info, frame), frame.Clock);
            if (Memory.Comeback.Holds(Race, this, frame))
            {
                while (Memory.Comeback.IsFeeding)
                {
                    var started = Stopwatch.GetTimestamp();
                    Memory.Comeback.Go(Race);
                    var took = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    (Slices, Took, Longest) = (Slices + 1, Took + took, Math.Max(Longest, took));
                }
                return;
            }
            Memory.Before(Race, frame, Info);
            Race.Update(frame, Info);
            Memory.After(Race);
        }

        private RaceInfo Named(RaceInfo info, Frame frame)
        {
            if (ReferenceEquals(info, _facts)) return Info;
            _facts = info;
            return info with { EventKey = KeyOf(info, frame) };
        }

        /// <summary>Without a word: nothing is finished.</summary>
        public void Dispose() => Memory.Dispose();

        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero).AddSeconds(_clock);

        public Sim Sim => Sim.IRacing;
        public IReadOnlyList<string> ProcessNames => [];
        public nint NewsEvent => 0;
        public RaceInfo Info { get; private set; } = RaceInfo.Empty;
        public string? Problem => null;

        public ReadResult Read(Frame frame) => ReadResult.Nothing;

        public void Close()
        {
        }
    }
}
