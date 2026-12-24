using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

public sealed class DayOneLetters(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Letters(Sim sim)
    {
        // An evening before the race teaches it something.
        var script = DemoScript.Busy with { Sim = sim, Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1, Formation = 60, FuelAtStart = 0.9f, RaceSeconds = 7200 };
        var before = new RunningGame(script with { Seed = 77 }, sim == Sim.IRacing ? "iracing-70-0" : "");
        var first = new AppRun(_folder, before, time: new WallClock(before));
        before.Run(2500, 0.5, first);
        first.Dispose();
        var game = new RunningGame(script, sim == Sim.IRacing ? "iracing-71-0" : "") { Clock = 20_000 };
        using var whole = new AppRun(_folder + "-w", game, time: new WallClock(game));
        var app = new AppRun(_folder, game, time: new WallClock(game));
        foreach (var time in new[] { 40.0, 200, 1500 })
        {
            game.Run(time, 0.25, whole, app);
            output.WriteLine($"{time}: whole {Say(whole.Race)}\n   app {Say(app.Race)}");
        }
        app.Crash();
        game.Run(1540, 0.25, whole);
        app = new AppRun(_folder, game, time: new WallClock(game));
        game.Run(1560, 0.25, whole, app);
        output.WriteLine(app.Comeback!.Note);
        output.WriteLine($"after: whole {Say(whole.Race)}\n   app {Say(app.Race)}");
        game.Run(1700, 0.25, whole, app);
        output.WriteLine($"later: whole {Say(whole.Race)}\n   app {Say(app.Race)}");
        app.Dispose();
        Directory.Delete(_folder + "-w", recursive: true);
    }

    private static string Say(RaceState race) => $"letters [{string.Join("; ", race.Strategy.Letters.Select(letter => $"{letter.Letter}: {string.Join(",", letter.Plan.Stops.Select(stop => $"{stop.Lap}{stop.Tyres}"))}"))}] plan {(race.Strategy.Plan is { } plan ? string.Join(",", plan.Stops.Select(stop => $"{stop.Lap}{stop.Tyres}")) : "none")} goal {race.Strategy.Goal.Kind} window {race.Strategy.Window} net {race.Strategy.NetPosition} loss {race.Strategy.PitLoss.Value:F1}";
}
