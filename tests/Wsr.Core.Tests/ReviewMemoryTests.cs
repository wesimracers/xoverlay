using Wsr.Core.Demo;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>What became of a race: it is there when the driver has just finished, and it is there next week.</summary>
public sealed class ReviewMemoryTests : IDisposable
{
    /// <summary>Two fast cars and five of the driver's class, eight laps; the last one is two seconds a lap slower than the others.</summary>
    private static readonly DemoScript Sprint = DemoScript.Dry with { Field = [(DemoScript.Gtp, 2), (DemoScript.Gt3, 5)], Player = 4, RaceSeconds = 800, Formation = 20, Plants = [new Plant(PlantKind.SlowPlace, 0, 9999, Car: 6, Length: 1, Strength: 0.02f)] };
    /// <summary>Until everybody is home.</summary>
    private const double Whole = 1050;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void As_soon_as_the_driver_is_home_his_race_is_there_although_the_game_still_runs()
    {
        using var evening = new Evening(_folder);
        IPastRaces page = evening.Memory;
        evening.Run(until: () => evening.Race.Laps[4].Finished);
        evening.Run(1);
        Assert.Empty(page.Sessions);                // there is an entry, but it is some minutes old
        evening.Run(5);
        var race = Opened(page);
        Assert.Equal(SessionEnd.Finished, race.End);
        var winner = Enumerable.Range(2, 5).MinBy(car => evening.Simulator.LineCrossings(car).ElementAtOrDefault(race.Laps) is > 0 and var at ? at : double.MaxValue);
        Assert.Equal((1, evening.Simulator.Info.Driver(winner)!.CarNumber, race.Laps), (race.Bills[0].Place, race.Bills[0].Number, race.Bills[0].Laps));
        Assert.Equal(evening.Simulator.LineCrossings(4)[race.Laps] - evening.Simulator.LineCrossings(winner)[race.Laps], race.Bills[0].Gap, 0.1);
        Assert.Equal(20, race.Bills[0].Sections.Count);
        // Those behind him come home later: then they are compared over the whole race too.
        Assert.Contains(race.Bills, bill => bill.Laps < race.Laps);
        evening.Run(120);
        Assert.Equal(Enumerable.Range(1, 5).Where(place => place != race.ClassPlace), Opened(page).Bills.Select(bill => bill.Place));
        Assert.All(Opened(page).Bills, bill => Assert.Equal(race.Laps, bill.Laps));
    }

    [Fact]
    public void Next_week_it_is_still_the_same()
    {
        SessionRecord now;
        using (var evening = new Evening(_folder))
        {
            evening.Memory.Calls = () => [new(4, "Hold.", "", null), new(9, "Fuel for two laps.", "", false, "1.5 laps off", 1.5f)];
            evening.Memory.Smoothness = () => new SmoothnessReport(20, [new Hitch(3, 84, 120, float.NaN, OwnWork.Asleep, 0.2f, 94, "OBS")]);
            evening.Run(Whole);
            evening.Next();                         // the frame of the next session is what ends this one
            now = Opened(evening.Memory, last: true);
        }
        using var later = new RaceMemory(_folder, RunAtOnce.Instance);
        var then = Opened(later, last: true);
        Assert.Equal(4, then.Bills.Count);
        foreach (var (before, after) in now.Bills.Zip(then.Bills))
        {
            Assert.Equal((before.Number, before.Place, before.Laps, before.Gap), (after.Number, after.Place, after.Laps, after.Gap));
            Assert.Equal(before.Lines.Select(line => (line.Part, line.Seconds, line.MyCount, line.TheirCount)), after.Lines.Select(line => (line.Part, line.Seconds, line.MyCount, line.TheirCount)));
            Assert.Equal(20, after.Sections.Count);
        }
        Assert.Equal(now.Calls, then.Calls);
        Assert.Equal(("One hitch, on lap 3. Memory was 94 % full. OBS was busy at the same time. This app was asleep.", float.NaN), (then.Smoothness!.Line, then.Smoothness.Hitches[0].Stood));
        // The list of many races does not carry all that around.
        Assert.All(later.History.All, race => Assert.Empty(race.Bills));
        Assert.All(later.History.All, race => Assert.Null(race.Smoothness));
    }

    [Fact]
    public void The_summary_gets_the_bill_too()
    {
        using var evening = new Evening(_folder, raceSeconds: 1200);       // a summary needs eleven laps
        evening.Run(1450);
        evening.Race.End();
        var race = Opened(evening.Memory, last: true);
        var text = File.ReadAllText(Path.Combine(_folder, "summaries", Assert.Single(race.Numbers)));
        Assert.Contains("\"timeToOthers\"", text, StringComparison.Ordinal);
        Assert.Contains($"\"secondsBehind\":{race.Bills[0].Gap}", text, StringComparison.Ordinal);
        Assert.Contains("\"lapToLap\":", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_race_that_went_on_after_a_restart_keeps_what_both_parts_know()
    {
        var bill = new RaceBill { Number = "3", Laps = 20, Gap = 4 };
        var hitch = new Hitch(3, 84, 120, float.NaN, OwnWork.Asleep, 0.2f);
        var first = new SessionRecord { Id = "261224-200000", Bills = [bill], Calls = [new(4, "Hold.", "", null)], Smoothness = new(30, [hitch]) };
        var joined = new SessionRecord { Id = "261224-210000", Bills = [bill with { Laps = 60 }], Calls = [new(50, "Box.", "", null)], Smoothness = new(60, [hitch with { Lap = 51 }], 2) }.After(first);
        Assert.Equal((60, 2, 90f, 2), (joined.Bills[0].Laps, joined.Calls.Count, joined.Smoothness!.Minutes, joined.Smoothness.More));
        Assert.Equal([3, 51], joined.Smoothness.Hitches.Select(one => one.Lap));
        // The second part was too short for a bill of its own, and nobody watched it.
        joined = new SessionRecord { Id = "261224-210000" }.After(first);
        Assert.Equal((20, 1, 30f), (joined.Bills[0].Laps, joined.Calls.Count, joined.Smoothness!.Minutes));
    }

    [Fact]
    public void A_practice_has_no_bill()
    {
        using var evening = new Evening(_folder);
        evening.Run(500, evening.Simulator.Info with { Sessions = [new SessionItem(0, SessionKind.Practice, "PRACTICE", 3600, -1)] });
        evening.Race.GoSilent();
        evening.Race.End();
        Assert.Empty(Opened(evening.Memory, last: true).Bills);
    }

    private static SessionRecord Opened(IPastRaces page, bool last = false)
    {
        var id = last ? page.Sessions[^1].Id : Assert.Single(page.Sessions).Id;
        page.Open(id);
        return page.Open(id)!;
    }

    /// <summary>An evening with the app's whole memory behind it.</summary>
    private sealed class Evening : IDisposable
    {
        private double _before;

        public Evening(string folder, float raceSeconds = 800)
        {
            Simulator = new RaceSimulator(Sprint with { RaceSeconds = raceSeconds });
            Memory = new RaceMemory(folder, RunAtOnce.Instance);
            Memory.Apply(new AppSettings { Recording = new RecordingSettings { On = true } });
            Race = new RaceState(Memory.Knowledge);
        }

        public RaceMemory Memory { get; }
        public RaceState Race { get; }
        public RaceSimulator Simulator { get; private set; }
        private Frame Frame { get; } = new();

        public void Run(double seconds, RaceInfo? info = null) => Simulator.RunUntil(Simulator.Time + seconds, 0.2, Frame, _ => Take(info));

        public void Run(Func<bool> until)
        {
            while (!until()) Run(0.2);
        }

        public void Next()
        {
            (_before, Simulator) = (Frame.Clock, new RaceSimulator(Sprint with { Seed = 99, Player = 2 }));
            Run(10);
        }

        private void Take(RaceInfo? info)
        {
            Frame.Clock += _before;
            Memory.Before(Race, Frame, info ?? Simulator.Info);
            Race.Update(Frame, info ?? Simulator.Info);
            Memory.After(Race);
        }

        public void Dispose() => Memory.Dispose();
    }
}
