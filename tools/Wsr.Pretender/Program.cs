using System.Diagnostics;
using System.Globalization;
using Wsr.Core.Demo;
using Wsr.Core.Model;

namespace Wsr.Pretender;

/// <summary>
/// Pretends to be iRacing, Le Mans Ultimate or rFactor 2: a simulated race in the real shared memory of the game, behind a
/// window that fills the screen like a game. For trying the finished app without a game, and for the tests on real Windows.
/// Copied under the name of the game ("iRacingSim64DX11.exe") it is found by everything that looks for its program too.
/// <para>Usage: iracing|lmu|rf2 [scene=busy|dry|drying|rain] [seed=23] [race=3600] [event=71234567] [at=900] [minutes=10] [speed=1] [window=yes|no] [log=file]</para>
/// </summary>
internal static class Program
{
    private const double Rate = 60;

    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("iracing" or "lmu" or "rf2")) return 2;
        var sim = args[0] switch { "lmu" => Sim.LeMansUltimate, "rf2" => Sim.RFactor2, _ => Sim.IRacing };
        var script = Option("scene", "busy") switch { "dry" => DemoScript.Dry, "drying" => DemoScript.Drying, "rain" => DemoScript.RainBegins, _ => DemoScript.Busy } with { Sim = sim };
        script = script with { Seed = int.Parse(Option("seed", $"{script.Seed}"), CultureInfo.InvariantCulture), RaceSeconds = float.Parse(Option("race", "3600"), CultureInfo.InvariantCulture) };
        var log = Option("log", "") is { Length: > 0 } path ? new StreamWriter(path) { AutoFlush = true } : StreamWriter.Null;
        var speed = double.Parse(Option("speed", "1"), CultureInfo.InvariantCulture);
        var (race, frame) = (new RaceSimulator(script), new Frame());
        race.RunUntil(double.Parse(Option("at", "900"), CultureInfo.InvariantCulture), 0.25, frame, _ => { });
        using IPretendGame game = sim == Sim.IRacing ? new PretendIRacing(race, frame, log, int.Parse(Option("event", "71234567"), CultureInfo.InvariantCulture)) : new PretendEngine(sim, race, frame);
        using var window = Option("window", "yes") == "yes" ? new GameWindow(args[0] switch { "lmu" => "Le Mans Ultimate", "rf2" => "rFactor 2", _ => "iRacing.com Simulator" }, game) : null;
        log.WriteLine($"ready with {race.CarCount} cars at {race.Time:F0} s");

        var (watch, end) = (Stopwatch.StartNew(), double.Parse(Option("minutes", "10"), CultureInfo.InvariantCulture) * 60);
        for (var rows = 0; watch.Elapsed.TotalSeconds < end && window is not { Closed: true };)
        {
            if (watch.Elapsed.TotalSeconds * Rate < rows)
            {
                Thread.Sleep(1);
                continue;
            }
            race.Step(speed / Rate, frame);
            game.Show(race, frame, rows++);
        }
        log.WriteLine("closed");
        return 0;

        string Option(string name, string usual) => args.FirstOrDefault(arg => arg.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? usual;
    }
}

/// <summary>What one game shows to other programs.</summary>
internal interface IPretendGame : IDisposable
{
    /// <param name="row">Counts up, sixty times per second.</param>
    void Show(RaceSimulator race, Frame frame, int row);

    /// <summary>A message that went to all windows, for example iRacing's pit settings.</summary>
    void Receive(uint message, uint command, int amount);
}
