using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Tests;

namespace Wsr.Pretender;

/// <summary>
/// Pretends to be iRacing, Le Mans Ultimate or rFactor 2: a simulated race in the real shared memory of the game, behind a
/// window that fills the screen like a game. For trying the finished app without a game, and for the tests on real Windows.
/// Copied under the name of the game ("iRacingSim64DX11.exe") it is found by everything that looks for its program too.
/// <para>Usage: iracing|lmu|rf2 [scene=busy|dry|drying|rain] [cars=128] [seed=23] [race=3600] [event=71234567] [at=900] [minutes=10] [speed=1] [window=yes|no] [log=file]</para>
/// <para>orders=file: every line that somebody writes into it while the game runs is an order. "garage": the driver gets out; "drive": and in again</para>
/// <para>iracing replay=yes: a replay that somebody has saved, with practice, qualifying and race. It begins in the race at the second "at". Orders: "speed -4", "jump 2 900" (session and second),
/// "next" (session), "camera 12" (car), "blink 0.8" (seconds), "close", "open 5" (the same field on another evening, with this seed)</para>
/// <para>iracing coach=(a folder for documents) [leaves=(second)]: one car alone against the lap of a coach, see <see cref="PretendCoach"/></para>
/// </summary>
internal static partial class Program
{
    private const double Rate = 60;

    /// <summary>Windows wakes a waiting program every 16 ms if it does not ask for more. The rows of a real game come in equal steps.</summary>
    [LibraryImport("winmm")]
    private static partial uint timeBeginPeriod(uint milliseconds);

    /// <summary>One row after the other, sixty times per second.</summary>
    private static void Run(double seconds, GameWindow? window, Action<int> show)
    {
        var watch = Stopwatch.StartNew();
        for (var rows = 0; watch.Elapsed.TotalSeconds < seconds && window is not { Closed: true };)
            if (watch.Elapsed.TotalSeconds * Rate < rows) Thread.Sleep(1);
            else show(rows++);
    }

    /// <param name="at">Second of the race.</param>
    private static void Replay(DemoScript script, double at, int number, Orders orders, TextWriter log, double seconds)
    {
        var file = Saved(script, number);
        file.JumpTo(2, at);
        using var game = new PretendIRacing(file, log);
        using var window = new GameWindow("iRacing.com Simulator", game);
        log.WriteLine($"ready with {file.Pictures} pictures");
        var isOpen = true;
        Run(seconds, window, _ =>
        {
            foreach (var order in orders.New())
            {
                log.WriteLine($"{string.Join(' ', order)} at {file.Time:F1} s of session {file.SessionNow}");
                var numbers = order.Skip(1).Select(word => double.Parse(word, CultureInfo.InvariantCulture)).ToArray();
                switch (order[0])
                {
                    case "speed": file.Speed = numbers[0]; break;
                    case "jump": file.JumpTo((int)numbers[0], numbers[1]); break;
                    case "next": file.NextSession(); break;
                    case "camera": file.Watched = (int)numbers[0]; break;
                    case "blink": file.Blink(numbers[0]); break;
                    case "close":
                        isOpen = false;
                        game.Close();
                        break;
                    case "open":
                        file = Saved(script with { Seed = (int)numbers[0] }, number + (int)numbers[0]);
                        game.Load(file);
                        isOpen = true;
                        break;
                }
            }
            if (isOpen) game.Show(file);
        });
    }

    /// <summary>An evening of three sessions as iRacing keeps it.</summary>
    private static FakeIRacingReplay Saved(DemoScript race, int number) => new(race.Player, number, (SessionKind.Practice, race with { Formation = 0, RaceSeconds = 180, Seed = race.Seed + 1 }, 180),
        (SessionKind.Qualifying, race with { Formation = 0, RaceSeconds = 300, Seed = race.Seed + 2 }, 300), (SessionKind.Race, race, race.Formation + race.RaceSeconds + 300));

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
        var (orders, end) = (new Orders(Option("orders", "")), double.Parse(Option("minutes", "10"), CultureInfo.InvariantCulture) * 60);
        if (Option("replay", "no") == "yes")
        {
            Replay(script, double.Parse(Option("at", "0"), CultureInfo.InvariantCulture), int.Parse(Option("event", "71234567"), CultureInfo.InvariantCulture), orders, log, end);
            return 0;
        }
        var speed = double.Parse(Option("speed", "1"), CultureInfo.InvariantCulture);
        var coach = documents.Length > 0 ? new PretendCoach(documents, double.Parse(Option("leaves", "1e9"), CultureInfo.InvariantCulture), log) : null;
        var (race, frame) = (new RaceSimulator(script), new Frame());
        race.RunUntil(double.Parse(Option("at", "900"), CultureInfo.InvariantCulture), 0.25, frame, _ => { });
        using IPretendGame game = sim == Sim.IRacing ? new PretendIRacing(race, frame, log, int.Parse(Option("event", "71234567"), CultureInfo.InvariantCulture)) : new PretendEngine(sim, race, frame);
        using var window = Option("window", "yes") == "yes" ? new GameWindow(args[0] switch { "lmu" => "Le Mans Ultimate", "rf2" => "rFactor 2", _ => "iRacing.com Simulator" }, game) : null;
        log.WriteLine($"ready with {race.CarCount} cars at {race.Time:F0} s");

        var isInGarage = false;
        Run(end, window, rows =>
        {
            foreach (var order in orders.New()) isInGarage = order[0] == "garage";
            race.Step(speed / Rate, frame);
            coach?.Follow(race, frame, rows / Rate);
            if (isInGarage)
            {
                // The road does not know him any more, the table of the game does.
                ref var me = ref frame.Cars[frame.PlayerIndex];
                me = CarSample.Unknown with { Position = me.Position, ClassPosition = me.ClassPosition, LastLap = me.LastLap, BestLap = me.BestLap, PitStops = me.PitStops };
                frame.Player.Clear();
                frame.Player.InGarage = frame.Player.GarageScreenVisible = true;
            }
            game.Show(race, frame, rows);
        });
        log.WriteLine("closed");
        return 0;

        string Option(string name, string usual) => args.FirstOrDefault(arg => arg.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? usual;
    }
}

/// <summary>Lines that somebody writes into a file while the game runs.</summary>
internal sealed class Orders(string path)
{
    private int _known, _looks;

    /// <summary>The words of every line that is new.</summary>
    public IEnumerable<string[]> New()
    {
        const int every = 6;
        if (path.Length == 0 || _looks++ % every != 0 || !File.Exists(path)) return [];
        try
        {
            using var from = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            var lines = from.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var news = lines.Skip(_known).Select(line => line.Split(' ')).ToList();
            _known = lines.Length;
            return news;
        }
        catch (IOException)
        {
            // Somebody is writing into it right now.
            return [];
        }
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
