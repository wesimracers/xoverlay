using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Model;
using Wsr.Core.Recording;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>
/// Whole evenings on which nothing goes well. The app falls over again and again: on the grid, in a pit stop, in the last
/// lap, behind the flag. He leaves the server, looks into another session, opens a replay, switches the recording off and
/// hands the car over, and cars lose their connection. A second app sees all of it. What the first one claims to know must be
/// what the second one knows. Every number stands for an evening on which that was once not so.
/// </summary>
public sealed class DayOneEveningTests : IDisposable
{
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1, Formation = 20 };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(18)]
    [InlineData(81)]
    [InlineData(111)]
    [InlineData(211)]
    [InlineData(320)]
    [InlineData(324)]
    public void Whatever_happens_on_an_evening_nothing_is_made_up(int evening)
    {
        var random = new Random(evening);
        var sim = (evening % 3) switch { 0 => Sim.IRacing, 1 => Sim.LeMansUltimate, _ => Sim.RFactor2 };
        var game = new RunningGame(Small with { Sim = sim, Seed = evening, RaceSeconds = 900, FuelAtStart = 0.12f + (0.1f * random.NextSingle()), Noise = 0.004f, Plants = random.Next(2) == 0 ? [] : [new Plant(PlantKind.Penalty, 200, 201, random.Next(12))] },
            sim == Sim.IRacing ? "iracing-71-0" : "");
        var gone = Enumerable.Range(0, random.Next(4)).Select(_ => (Car: random.Next(12), From: random.Next(40, 750), For: random.Next(3, 120))).ToList();
        var (rests, back) = (random.Next(2) == 0 ? double.NaN : random.Next(200, 800), random.Next(60, 300));
        game.Twist = frame =>
        {
            foreach (var (car, from, seconds) in gone)
                if (frame.SessionTime > from && frame.SessionTime < from + seconds) frame.Cars[car] = CarSample.Unknown with { LapsCompleted = frame.Cars[car].LapsCompleted, PitStops = frame.Cars[car].PitStops };
            if (frame.SessionTime > rests && frame.SessionTime < rests + back) frame.Player.Driving = false;
            // iRacing does not say who has finished.
            for (var car = 0; sim == Sim.IRacing && car < frame.CarCount; car++)
                if (frame.Cars[car].InWorld) frame.Cars[car].Outcome = CarOutcome.Running;
        };
        var log = new List<string>();
        double Steady() => game.Clock + game.Wall;
        using var whole = new AppRun(Path.Combine(_folder, "whole"), new GameWindow(game, 1), Steady, time: new WallClock(Steady));
        var (app, visits, step) = (Open(), 100, new[] { 0.1, 0.25, 0.4 }[random.Next(3)]);
        for (var events = 0; events < 7 && game.Race.Time < 1100; events++)
        {
            Go(random.Next(events == 0 ? 8 : 15, 200), both: true);
            switch (random.Next(8))
            {
                case 0 or 1 or 2:
                    if (random.Next(3) == 0) app.Dispose();
                    else app.Crash();
                    if (random.Next(2) == 0) game.Reboot();
                    Go(random.Next(1, 90), both: false);
                    app = Open();
                    break;
                case 3:     // Leaves the server. In LMU and rFactor 2 every visit has another number.
                    Go(random.Next(1, 90), both: false);
                    if (sim != Sim.IRacing) app.Look(new GameWindow(game, ++visits));
                    break;
                case 4:
                    var elsewhere = new RunningGame(Small with { Sim = sim, Seed = evening + 500 }, sim == Sim.IRacing ? "iracing-99-0" : "");
                    elsewhere.Facts = elsewhere.Facts with { Track = elsewhere.Facts.Track with { Key = "elsewhere" } };
                    Watch(new GameWindow(elsewhere, ++visits), random.Next(20, 100), () => elsewhere.Step(step));
                    break;
                case 5 when sim == Sim.IRacing:
                    Watch(new ReplayWindow(), random.Next(5, 60));
                    break;
                case 6:
                    app.Memory.Record(false);
                    Go(random.Next(5, 60), both: true);
                    app.Memory.Record(true);
                    break;
            }
            // Some things the games say only seconds after the line.
            Go(8, both: true);
            Compare();
        }
        Go(1300 - game.Race.Time, both: true);
        Compare();
        app.Dispose();

        AppRun Open() => new(Path.Combine(_folder, "app"), game, time: new WallClock(game));

        void Go(double seconds, bool both)
        {
            for (var until = game.Race.Time + seconds; game.Race.Time < until;)
            {
                game.Run(Math.Min(until, game.Race.Time + 3), step, both ? [whole, app] : [whole]);
                if (game.Race.Time > 435) log.Add($"{game.Race.Time:F1}: {(both ? "sees" : "away")} world {game.Truth.Cars[10].InWorld} game {game.Truth.Cars[10].PitStops} | app world {app.Race.Frame.Cars[10].InWorld} frame {app.Race.Frame.Cars[10].PitStops} count {app.Race.Pits[10].Count} complete {app.Race.Pits[10].Complete} stint {app.Race.Pits[10].StintFrom} lane {app.Race.Pits[10].InLane} visiting {app.Race.Pits[10].Visiting} note {app.Comeback!.Note}");
            }
        }

        void Watch(IGameReader other, double seconds, Action? goesOn = null)
        {
            app.Look(other);
            for (var until = game.Race.Time + seconds; game.Race.Time < until; goesOn?.Invoke()) game.Run(game.Race.Time + step, step, whole, app);
            app.Look(new GameWindow(game, sim == Sim.IRacing ? 99 : ++visits));
        }

        void Compare()
        {
            // Who has begun empty knows nothing in the first seconds.
            if (game.Race.Time > 625) throw new InvalidOperationException(string.Join(" ; ", log));
        }
    }
}
