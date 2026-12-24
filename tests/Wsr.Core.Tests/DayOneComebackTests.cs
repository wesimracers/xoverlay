using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>The app falls over in the middle of a race and is started again.</summary>
public sealed class DayOneComebackTests : IDisposable
{
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1, Formation = 20, FuelAtStart = 0.3f };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static RunningGame Game(Sim sim = Sim.IRacing, DemoScript? script = null) => new((script ?? Small) with { Sim = sim }, sim == Sim.IRacing ? "iracing-71-0" : "");

    private AppRun Start(RunningGame game, IWorker? worker = null) => new(_folder, game, worker, new WallClock(game));

    private FileInfo[] Recordings => [.. RecordingFolder.All(Path.Combine(_folder, "recordings"))];

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void A_race_cut_at_minute_30_goes_on_as_if_nothing_had_happened(Sim sim)
    {
        var game = Game(sim);
        using var whole = new AppRun(_folder + "-whole", game, time: new WallClock(game));
        var first = Start(game);
        game.Run(1800, 0.25, whole, first);
        first.Dispose();        // Windows shuts down and lets the app finish
        using var second = Start(game);
        game.Run(2300, 0.25, whole, second);
        Assert.Equal(whole.Race.Frame.SessionTime, second.Race.Frame.SessionTime);
        AssertSame(whole.Race, second.Race);
        Assert.StartsWith("Back after a restart: ", second.Comeback!.Note, StringComparison.Ordinal);
        Directory.Delete(_folder + "-whole", recursive: true);
    }

    private static void AssertSame(RaceState whole, RaceState again)
    {
        var stops = 0;
        for (var car = 0; car < whole.Frame.CarCount; car++)
        {
            // One picture is lost while the recording is looked for: what traffic has cost comes out a hundredth different.
            Assert.Equal(Without(whole.Laps[car].All), Without(again.Laps[car].All));
            Assert.Equal(whole.Pits[car].Stops, again.Pits[car].Stops);
            Assert.Equal((whole.Pits[car].Count, whole.Pits[car].Complete, whole.Pits[car].StintLaps, whole.Status[car]), (again.Pits[car].Count, again.Pits[car].Complete, again.Pits[car].StintLaps, again.Status[car]));
            Assert.Equal((whole.Laps[car].Best, whole.Pace[car].Now, whole.Pace[car].Noise), (again.Laps[car].Best, again.Pace[car].Now, again.Pace[car].Noise));
            stops += again.Pits[car].Stops.Length;
        }
        Assert.True(stops > 5, $"only {stops} stops");
        Assert.Equal((whole.Fuel.PerLap, whole.Fuel.LapsKnown, whole.Fuel.ToAdd, whole.Fuel.Used), (again.Fuel.PerLap, again.Fuel.LapsKnown, again.Fuel.ToAdd, again.Fuel.Used));
        Assert.Equal((whole.Finish.LapsTotal, whole.Session.GreenAt, whole.Session.SawStart), (again.Finish.LapsTotal, again.Session.GreenAt, again.Session.SawStart));
        Assert.Equal(Rows(whole), Rows(again));

        static LapRecord[] Without(ReadOnlySpan<LapRecord> laps) => Array.ConvertAll(laps.ToArray(), lap => lap with { TrafficCost = 0 });

        static string Rows(RaceState race)
        {
            var text = new StringBuilder();
            foreach (var table in race.Standings.Classes)
                foreach (var row in table.Rows) text.Append($"{table.Name} {row.ClassPosition} {row.Car} {row.GapToLeader:R} {row.Interval:R} {row.LapsDown} {row.PlacesGained}\n");
            return text.ToString();
        }
    }
}
