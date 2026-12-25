using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Wsr.Core.Demo;
using Wsr.Core.Model;

namespace Wsr.Pretender;

/// <summary>
/// Pretends to be iRacing, Le Mans Ultimate or rFactor 2: a simulated race in the real shared memory of the game, behind a
/// window that fills the screen like a game. For trying the finished app without a game, and for the tests on real Windows.
/// Copied under the name of the game ("iRacingSim64DX11.exe") it is found by everything that looks for its program too.
/// <para>Usage: iracing|lmu|rf2 [scene=busy|dry|drying|rain] [cars=128] [seed=23] [race=3600] [event=71234567] [at=900] [minutes=10] [speed=1] [window=yes|no] [log=file]</para>
/// <para>iracing replay=yes: a replay that somebody has saved, at any speed</para>
/// <para>iracing coach=(a folder for documents) [leaves=(second)]: one car alone against the lap of a coach, see <see cref="PretendCoach"/></para>
/// </summary>
internal static partial class Program
{
    private const double Rate = 60;

    /// <summary>Windows wakes a waiting program every 16 ms if it does not ask for more. The rows of a real game come in equal steps.</summary>
    [LibraryImport("winmm")]
    private static partial uint timeBeginPeriod(uint milliseconds);

    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("iracing" or "lmu" or "rf2")) return 2;
        timeBeginPeriod(1);
        var sim = args[0] switch { "lmu" => Sim.LeMansUltimate, "rf2" => Sim.RFactor2, _ => Sim.IRacing };
        var documents = Option("coach", "");
        var script = documents.Length > 0 ? PretendCoach.Script : Option("scene", "busy") switch { "dry" => DemoScript.Dry, "drying" => DemoScript.Drying, "rain" => DemoScript.RainBegins, _ => DemoScript.Busy };
        var usual = script.Field.Sum(part => part.Cars);
        var cars = int.Parse(Option("cars", $"{usual}"), CultureInfo.InvariantCulture);
        script = script with
        {
            Sim = sim, Seed = int.Parse(Option("seed", script.Seed.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture),
            RaceSeconds = float.Parse(Option("race", script.RaceSeconds.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture),
            Field = [.. script.Field.Select(part => (part.Class, part.Cars * cars / usual))],
        };
        var log = Option("log", "") is { Length: > 0 } path ? new StreamWriter(path) { AutoFlush = true } : StreamWriter.Null;
        var speed = double.Parse(Option("speed", "1"), CultureInfo.InvariantCulture);
        var coach = documents.Length > 0 ? new PretendCoach(documents, double.Parse(Option("leaves", "1e9"), CultureInfo.InvariantCulture), log) : null;
        var (race, frame) = (new RaceSimulator(script), new Frame());
        race.RunUntil(double.Parse(Option("at", "900"), CultureInfo.InvariantCulture), 0.25, frame, _ => { });
        using IPretendGame game = sim == Sim.IRacing ? new PretendIRacing(race, frame, log, int.Parse(Option("event", "71234567"), CultureInfo.InvariantCulture), isFile: Option("replay", "no") == "yes") : new PretendEngine(sim, race, frame);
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
            coach?.Follow(race, frame, rows / Rate);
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
