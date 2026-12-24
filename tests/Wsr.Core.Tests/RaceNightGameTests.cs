using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>
/// Whole evenings on which the game itself stumbles, read by our real readers out of its memory: it falls over and comes back
/// with an empty one, hangs, writes half a row, the PC sleeps, the driver goes to the menu or gets out, and the app falls over
/// too. A second app looks at a game that never stumbles. What the first one claims to know must be what the second one knows.
/// More and longer ones: WSR_NIGHTS=500, beginning with WSR_NIGHT=1000.
/// </summary>
public sealed class RaceNightGameTests : IDisposable
{
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1 };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData(Sim.IRacing, 1)]
    [InlineData(Sim.LeMansUltimate, 1)]
    [InlineData(Sim.RFactor2, 1)]
    public void Whatever_the_game_itself_does_nothing_is_made_up(Sim sim, int night)
    {
        var (nights, seconds) = Environment.GetEnvironmentVariable("WSR_NIGHTS") is { } many ? (int.Parse(many), 900f) : (1, 240f);
        night = int.Parse(Environment.GetEnvironmentVariable("WSR_NIGHT") ?? $"{night}");
        var faults = new List<string>();
        for (var last = night + nights; night < last; night++)
        {
            var diary = new List<string>();
            try
            {
                Night(sim, night, seconds, diary);
            }
            catch (Exception error) when (nights > 1)
            {
                faults.Add($"{sim}, night {night}: {error.Message.ReplaceLineEndings(" ")}\n    {string.Join("\n    ", diary.TakeLast(4))}\n{string.Join('\n', (error.StackTrace ?? "").Split('\n').Where(line => line.Contains("Wsr.", StringComparison.Ordinal)).Take(4))}");
            }
        }
        Assert.True(faults.Count == 0, $"{faults.Count} of {nights} nights\n{string.Join("\n\n", faults.Take(25))}");
    }

    private void Night(Sim sim, int night, float seconds, List<string> diary)
    {
        var random = new Random(night);
        // The pretend LMU and rFactor 2 say that every race begins after a minute.
        var race = new RaceSimulator(Small with { Sim = sim, Seed = night, RaceSeconds = seconds, Formation = sim == Sim.IRacing ? 20 : 60, FuelAtStart = 0.12f + (0.1f * random.NextSingle()) });
        var (truth, step) = (new Frame(), new[] { 0.05, 0.1, 0.2 }[random.Next(3)]);
        IStage calm = Make(), wild = Make();
        var clock = 5000.0;
        var time = new WallClock(() => clock);
        var (finished, sleptAtTheEnd, wasOut) = (double.NaN, false, false);
        using var whole = new App(Path.Combine(_folder, $"{night}-whole"), calm.Reader, () => clock, time);
        var app = Open();
        try
        {
            for (var events = 0; events < 9 && race.Time < seconds + 150; events++)
            {
                Go(random.Next(events == 0 ? 5 : 12, 150), Mood.Fine);
                Event(random.Next(9));
                Go(9, Mood.Fine);
                Compare();
            }
            Go(seconds + 250 - race.Time, Mood.Fine);
            Compare();
        }
        finally
        {
            app.Dispose();
        }

        IStage Make() => sim == Sim.IRacing ? new IRacingStage(race) : new EngineStage(sim, race);

        App Open()
        {
            // Of a race that is over there is nothing to go on with.
            sleptAtTheEnd |= !double.IsNaN(whole.Race.Session.WonAt);
            return new App(Path.Combine(_folder, $"{night}-app"), wild.NewReader(), () => clock, time);
        }

        void Event(int which)
        {
            switch (which)
            {
                case 0 or 1:
                    Say("the game falls over");
                    wild.Exists = false;
                    Go(random.Next(3, 200), Mood.Gone);
                    if (random.Next(3) == 0) Restart();
                    wild.Restart(random);
                    if (random.Next(2) == 0) Go(random.Next(2, 40), Mood.OutOfTheCar);
                    wasOut = true;
                    break;
                case 2:
                    Say("the game hangs");
                    Go(random.Next(1, 60), Mood.Hangs);
                    break;
                case 3:
                    Say("the game tears its rows");
                    Go(random.Next(1, 20), Mood.Torn);
                    break;
                case 4:
                    Say("the app falls over");
                    app.Crash();
                    Go(random.Next(1, 90), Mood.Gone);
                    app = Open();
                    break;
                case 5:
                    Say("the PC sleeps, the race goes on without it");
                    var seconds = random.Next(20, 400);
                    Go(seconds, Mood.Gone);
                    break;
                case 6:
                    Say("he gets out for a while, and somebody else drives on");
                    wasOut = true;
                    Go(random.Next(3, 90), Mood.OutOfTheCar);
                    break;
                case 7:
                    Say("he goes to the menu");
                    Go(random.Next(3, 60), Mood.Menu);
                    break;
                default:
                    Say("he closes the app and opens it again");
                    Restart();
                    break;
            }
        }

        void Restart()
        {
            app.Dispose();
            app = Open();
        }

        void Say(string what) => diary.Add($"{race.Time:F0} s: {what}");

        void Go(double seconds, Mood mood)
        {
            for (var until = race.Time + seconds; race.Time < until;)
            {
                race.Step(step, truth);
                clock += step;
                calm.Show(truth, Mood.Fine, random);
                whole.Step();
                if (mood == Mood.Gone) continue;
                if (mood != Mood.Hangs) wild.Show(truth, mood, random);
                app.Step();
            }
        }

        void Compare()
        {
            // Who has slept through the finish can only guess how far apart they were.
            sleptAtTheEnd |= double.IsNaN(finished) && !double.IsNaN(whole.Race.Session.WonAt) && !(Math.Abs(app.Race.Session.WonAt - whole.Race.Session.WonAt) < 1);
            finished = whole.Race.Session.WonAt;
            if (sleptAtTheEnd || app.Race.Session.Settling || !app.Race.Live) return;
            try
            {
                Same();
            }
            catch (Xunit.Sdk.XunitException)
            {
                // At the line one of them can be a moment ahead of the other.
                Go(2, Mood.Fine);
                Same();
            }
        }

        void Same() => DayOneComebackTests.AssertNothingInvented(whole.Race, app.Race, sawAllFuel: !wasOut);
    }

    private enum Mood : byte { Fine, Hangs, Torn, OutOfTheCar, Menu, Gone }

    /// <summary>One game with its memory.</summary>
    private interface IStage
    {
        IGameReader Reader { get; }

        bool Exists { set; }

        IGameReader NewReader();

        void Show(Frame truth, Mood mood, Random random);

        /// <summary>Its program was started again: another memory, empty at first.</summary>
        void Restart(Random random);
    }

    private sealed class IRacingStage : IStage, IGameMemory
    {
        private readonly RaceSimulator _race;
        private FakeIRacing _game;
        private int _rows;

        public IRacingStage(RaceSimulator race)
        {
            _race = race;
            _game = Make();
            Reader = NewReader();
        }

        public IGameReader Reader { get; }

        public bool Exists { set => _game.Exists = value; }

        private FakeIRacing Make() => new() { LapMetres = _race.Info.Track.LengthMetres };

        public IGameReader NewReader() => new IRacingReader(this, NoCars.Instance, RunAtOnce.Instance);

        public void Restart(Random random) => (_game, _rows) = (Make(), 0);

        public void Show(Frame truth, Mood mood, Random random)
        {
            var drives = truth.Player.Driving;
            if (mood == Mood.OutOfTheCar) truth.Player.Driving = false;
            _game.Connected = mood != Mood.Menu;
            _game.Take(truth);
            // The text comes a moment after the first numbers, and is renewed every two seconds or so.
            if (_rows++ % 20 == 3) _game.WriteText(FakeIRacing.Describe(_race.Info, truth, truth.PlayerIndex));
            _game.Publish(finish: mood != Mood.Torn || random.Next(3) > 0);
            truth.Player.Driving = drives;
        }

        // The memory under this name, whichever run of the game has made it.
        private FakeIRacing? _open;

        public bool TryOpen()
        {
            if (_open == _game && _game.Exists) return true;
            if (_open is not null) return true;     // it lives on as long as we hold it
            if (!_game.Exists) return false;
            _open = _game;
            return true;
        }

        public bool IsOpen => _open is not null;
        public ReadOnlySpan<byte> Bytes => _open is { } game ? game.Block : default;
        public void Close() => _open = null;
        public void Dispose() => Close();
    }

    private sealed class EngineStage : IStage
    {
        private readonly RaceSimulator _race;
        private readonly FakeGame _game;
        private long _table;

        public EngineStage(Sim sim, RaceSimulator race) => (_race, _game) = (race, new FakeGame(sim) { Track = race.Info.Track.Name });

        public IGameReader Reader => _game.Reader;

        public bool Exists { set => _game.Running = value; }

        public IGameReader NewReader() => _game.NewReader();

        public void Restart(Random random) => _game.Running = true;

        public void Show(Frame truth, Mood mood, Random random)
        {
            _game.Now += Math.Max(0, truth.SessionTime - _game.Clock);
            _game.Show(_race, truth);
            _game.Driving = mood != Mood.OutOfTheCar;
            var cars = _game.Cars.ToArray();
            if (mood == Mood.Menu) _game.Cars.Clear();
            // Five tables a second, in both games at the same moments.
            var table = (long)Math.Floor((truth.SessionTime * 5) + 0.01);
            if (table != _table) _game.WriteTiming();
            _table = table;
            _game.WriteInstruments();
            if (mood == Mood.Torn && random.Next(3) == 0) _game.Writing = true;
            if (mood == Mood.Menu) _game.Cars.AddRange(cars);
        }
    }

    /// <summary>One run of the app: the race loop without Windows.</summary>
    private sealed class App : IDisposable
    {
        private readonly Frame _frame = new();
        private readonly IGameReader _reader;
        private readonly Func<double> _clock;
        private readonly RaceMemory _memory;
        private readonly Comeback _comeback;
        private bool _isConnected;

        public App(string folder, IGameReader reader, Func<double> clock, TimeProvider time)
        {
            (_reader, _clock, _memory) = (reader, clock, new RaceMemory(folder, RunAtOnce.Instance, time));
            _memory.Apply(new AppSettings());
            // The gaps of iRacing are those at the line. Who has not seen the last line cannot know them.
            Race = new RaceState(_memory.Recorder.Listen(_memory.Knowledge)) { Settings = new RaceSettings { LiveGaps = true } };
            _comeback = _memory.Comeback;
        }

        public RaceState Race { get; }

        private double Clock => _clock() + _comeback.Ahead;

        public void Step()
        {
            var result = _reader.Read(_frame);
            switch (result)
            {
                case ReadResult.Nothing:
                    if (_isConnected && Clock - Race.Frame.Clock >= 2) Race.GoSilent();
                    break;
                case ReadResult.NoGame:
                    if (!_isConnected) break;
                    _isConnected = false;
                    _reader.Close();
                    Race.GoSilent();
                    if (!_comeback.IsFeeding) Race.Keep();
                    break;
                default:
                    _isConnected = true;
                    _frame.Clock = Clock;
                    if (_comeback.Holds(Race, _reader, _frame)) break;
                    _frame.Clock = Clock;
                    _memory.Before(Race, _frame, _reader.Info);
                    Race.Update(_frame, _reader.Info);
                    _memory.After(Race);
                    break;
            }
            while (_comeback.IsFeeding) _comeback.Go(Race);
        }

        public void Crash() => _memory.Dispose();

        public void Dispose()
        {
            _comeback.End(Race);
            Race.End();
            _memory.Dispose();
        }
    }
}
