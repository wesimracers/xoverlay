using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>Meetings between the classes in a whole simulated race, compared with what really happened there.</summary>
public sealed class TrafficRaceTests
{
    private static readonly DemoScript Script = new() { Field = [(DemoScript.Gtp, 7), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 9)], RaceSeconds = 1500, Formation = 20, Player = 12, Seed = 5 };

    private readonly record struct Meeting(int Moment, int Fast, int Slow, float In, float Place);

    [Fact]
    public void Meetings_come_when_and_where_they_were_forecast()
    {
        var (race, simulator) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(Script));
        var (meetings, way, below) = (new List<Meeting>(), new List<double[]>(), new Dictionary<(int, int), bool>());
        var (named, early) = (0, 0);
        const double step = 0.5;
        simulator.RunUntil(1500, step, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            way.Add([.. Enumerable.Range(0, simulator.CarCount).Select(simulator.Distance)]);
            foreach (var item in race.Traffic.FasterBehind)
            {
                named += item.PlaceSure ? 1 : 0;
                early += item is { PlaceSure: true, MeetsIn: > 8 } ? 1 : 0;
            }
            if (simulator.Time < 250) return;
            for (var fast = 0; fast < simulator.CarCount; fast++)
            {
                for (var slow = 0; slow < simulator.CarCount; slow++)
                {
                    if (simulator.ClassOf(fast).Id >= simulator.ClassOf(slow).Id || frame.Cars[fast].OnPitRoad || frame.Cars[slow].OnPitRoad) continue;
                    var (seconds, place) = (0f, 0f);
                    var meets = (way[^1][slow] - way[^1][fast] + 1000) % 1 < 0.08 && race.Traffic.Meetings.Meet(fast, slow, 8, out seconds, out place);
                    if (meets && !below.GetValueOrDefault((fast, slow), true)) meetings.Add(new Meeting(way.Count - 1, fast, slow, seconds, place));
                    below[(fast, slow)] = meets;
                }
            }
        });

        var (all, time, right) = (0, 0, 0);
        foreach (var meeting in meetings)
        {
            var at = meeting.Moment;
            double Lead(int moment) => Math.Floor(way[moment][meeting.Fast] - way[moment][meeting.Slow]);
            bool Stopped(int car) => simulator.PitVisits(car).Any(visit => visit.In < (at * step) + 25 && visit.Out > at * step);
            if (at + 40 >= way.Count || Stopped(meeting.Fast) || Stopped(meeting.Slow)) continue;
            all++;
            var passed = at;
            while (passed < at + 40 && Lead(passed) <= Lead(at)) passed++;
            var off = way[passed][meeting.Slow] - meeting.Place;
            if (Math.Abs(((passed - at) * step) - meeting.In) <= 4) time++;
            if (Math.Abs(off - Math.Round(off)) <= 0.03) right++;
        }
        Assert.True(all > 60, $"only {all} meetings");
        Assert.True(time >= all * 0.8, $"{time} of {all} came within 4 s of the forecast");
        Assert.True(right >= all * 0.7, $"{right} of {all} came within 3% of the lap");
        Assert.True(named > 10, "no place was ever named");
        Assert.Equal(0, early);
    }
}
