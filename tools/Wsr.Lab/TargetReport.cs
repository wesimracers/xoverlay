using System.Globalization;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Lab;

/// <summary>
/// What a lap file says, without the name of the driver; and a drive out of telemetry files against its own best lap, played
/// through the frames as the app would have seen it: what was lost where and why, and how exactly the sound would have come.
/// </summary>
internal static class TargetReport
{
    public static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var target = args.Where(path => path.EndsWith(".blap", StringComparison.OrdinalIgnoreCase)).Select(Describe).LastOrDefault(lap => lap is not null);
        string[] drives = [.. args.Where(path => path.EndsWith(".ibt", StringComparison.OrdinalIgnoreCase))];
        if (drives.Length > 0) Compare(drives, target);
        return 0;
    }

    private static TargetLap? Describe(string path)
    {
        if (BlapFile.Read(File.ReadAllBytes(path)) is not var (head, lap))
        {
            Console.WriteLine($"{Path.GetFileName(path)}: no lap in it");
            return null;
        }
        Console.WriteLine($"{head.Car} at {head.Track}, version of {head.Build}: {lap.Time:F3} s, {lap.Length:F1} m, {lap.Steps} steps, full throttle {lap.Throttle.ToArray().Count(pedal => pedal > 242) * 100 / lap.Steps} %");
        for (var step = 1; step < lap.Steps; step++)
        {
            if (lap.Brake[step] < 13 || lap.Brake[step - 1] >= 13) continue;
            var (from, slowest, until) = (step, step, step);
            while (until < lap.Steps && (lap.Throttle[until] < 200 || lap.Brake[until] >= 13)) until++;
            for (var i = from; i < Math.Min(until + 20, lap.Steps); i++)
                if (lap.SpeedAt(i / (float)lap.Steps) < lap.SpeedAt(slowest / (float)lap.Steps)) slowest = i;
            Console.WriteLine($"  brakes at {lap.Length * from / lap.Steps,5:F0} m with {lap.SpeedAt(from / (float)lap.Steps) * 3.6f,3:F0} km/h, up to {lap.Brake[from..until].ToArray().Max() / 2.55f,3:F0} %, slowest {lap.SpeedAt(slowest / (float)lap.Steps) * 3.6f,3:F0} km/h in gear {lap.Gear[slowest]} at {lap.Length * slowest / lap.Steps,5:F0} m, foot down at {lap.Length * until / lap.Steps,5:F0} m");
            step = Math.Max(step, until);
        }
        return lap;
    }

    /// <summary>All files as one drive, twice: first for the best lap of all, then against it.</summary>
    private static void Compare(string[] drives, TargetLap? target)
    {
        if ((target ?? Play(drives, null).Target.Own) is not { } lap)
        {
            Console.WriteLine("no clean lap in it");
            return;
        }
        var plans = new CuePlans();
        var race = Play(drives, lap, plans.Take);
        Console.WriteLine($"against {lap.Time:F3} s, {race.Laps[race.Me].All.Length} laps, everywhere {race.Target.Everywhere * lap.Time:F2} s, all corners together {race.Target.Corners.Sum(corner => corner.Lost):F3} s");
        foreach (ref readonly var driven in race.Laps[race.Me].All) Console.Write($"  {driven.Time:F3}{(driven.IsClean ? "" : "*")}");
        Console.WriteLine();
        foreach (var corner in race.Target.Corners)
        {
            var place = race.Track.PlaceAt(corner.Corner.Apex);
            Console.WriteLine($"  {corner.Corner.Number,2} {(place.Turn > 0 ? $"turn {place.Turn}" : $"{corner.Corner.Apex * lap.Length:F0} m"),-8} lost {corner.Lost,6:F3} worth {corner.Worth,6:F3}  brakes later {corner.BrakesLater,5:F1} m  slowest {corner.SlowestFaster * 3.6f,5:F1} km/h  throttle {corner.ThrottleEarlier,5:F1} m  gear {corner.Gear}/{corner.HisGear}  {corner.Cause}{(corner.Clear ? ", CLEAR" : "")}  ({corner.Passes} passes, {corner.From * lap.Length:F0} to {corner.Until * lap.Length:F0} m)");
        }
        plans.Print();
    }

    private static RaceState Play(string[] drives, TargetLap? target, Action<RaceState, TargetCue>? each = null)
    {
        var race = new RaceState(NoKnowledge.Instance) { Settings = new RaceSettings { Target = new TargetSettings { Sound = true, OnlyTheWorst = false, Pace = CuePace.LikeTheTarget } } };
        var (clock, laps) = (0.0, 0);
        foreach (var path in drives)
        {
            var (before, begun) = (laps, false);
            TelemetryTape.Play(path, 1, clock, (frame, info) =>
            {
                ref var car = ref frame.Cars[0];
                if (!begun) (begun, before) = (true, laps - car.LapsCompleted);
                (frame.SessionTime, car.SeenAt, car.LapsCompleted, car.Lap) = (frame.Clock, frame.Clock, car.LapsCompleted + before, car.Lap + before);
                (clock, laps) = (frame.Clock, car.LapsCompleted);
                race.Update(frame, info);
                if (target is not null) race.Target.Choose(target);
                each?.Invoke(race, race.Target.Next);
            });
            clock += 1;
        }
        return race;
    }

    /// <summary>How far the announced moment was away from the real one, so many seconds before it. Only where he kept his foot down until then.</summary>
    private sealed class CuePlans
    {
        private static readonly double[] Before = [1.2, 0.8, 0.4, 0.2, 0.1];
        private readonly List<double>[] _errors = [.. Before.Select(_ => new List<double>())];
        private readonly List<(double Now, double At)> _said = [];
        private TargetCue _cue = TargetCue.None;
        private bool _lifted;

        public void Take(RaceState race, TargetCue cue)
        {
            if (cue.Kind != _cue.Kind || cue.Corner != _cue.Corner)
            {
                if (_cue.Kind == CueKind.Brake && !_lifted && _said.Count > 2 && _said[^1].At - _said[^1].Now < 0.1)
                    for (var i = 0; i < Before.Length; i++)
                        if (_said.FindIndex(one => _said[^1].At - one.Now <= Before[i]) is >= 0 and var at) _errors[i].Add(Math.Abs(_said[at].At - _said[^1].At) * 1000);
                (_cue, _lifted) = (cue, false);
                _said.Clear();
            }
            _said.Add((race.Now, cue.At));
            _lifted |= cue.At - race.Now < 1.2 && (race.Frame.Player.Brake > 0.05f || race.Frame.Player.Throttle < 0.95f);
        }

        public void Print()
        {
            foreach (var (errors, before) in _errors.Zip(Before))
            {
                errors.Sort();
                if (errors.Count > 0) Console.WriteLine($"  cue {before:F1} s before: {errors.Count} times, off by {errors[errors.Count / 2]:F0} ms in the middle, {errors[errors.Count * 95 / 100]:F0} in 95 of 100");
            }
        }
    }
}
