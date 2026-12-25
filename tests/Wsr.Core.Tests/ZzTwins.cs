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
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Tests;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

/// <summary>
/// Whole evenings on which the game itself stumbles, read by our real readers out of its memory: it falls over and comes back
/// with an empty one, hangs, writes half a row, the PC sleeps, the driver goes to the menu or gets out, and the app falls over
/// too. A second app looks at a game that never stumbles. What the first one claims to know must be what the second one knows.
/// More and longer ones: WSR_NIGHTS=500, beginning with WSR_NIGHT=1000.
/// </summary>
public sealed class ZzTwins(ITestOutputHelper output) : WithFolder
{
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1 };

    private static int Whole(string name, int usual) => int.Parse(Environment.GetEnvironmentVariable(name) ?? $"{usual}");

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Twins(Sim sim)
    {
        var (nights, first, seconds) = (Whole("ZZ_NIGHTS", 1), Whole("ZZ_NIGHT", 1), Whole("ZZ_SECONDS", 900));
        var errors = new List<string>();
        void Hear(Exception error)
        {
            lock (errors) errors.Add($"{error.GetType().Name}: {error.Message.Split('\n')[0]}\n    {string.Join("\n    ", (error.StackTrace ?? "").Split('\n').Where(line => line.Contains("Wsr.", StringComparison.Ordinal)).Take(5).Select(line => line.Trim().Split(" in ")[0]))}");
        }
        Log.Failed += Hear;
        for (var night = first; night < first + nights; night++)
        {
            _night = $"{sim} {night}";
            try
            {
                Night(sim, night, seconds, []);
            }
            catch (Exception error)
            {
                output.WriteLine($"NIGHT {_night} fell over: {error}");
                lock (errors) errors.Add($"NIGHT {_night} fell over: {error}");
            }
        }
        Log.Failed -= Hear;
        output.WriteLine($"=== {sim}: {nights} nights, {_looks} looks");
        foreach (var group in errors.GroupBy(error => error).OrderByDescending(group => group.Count())) output.WriteLine($"ERROR {group.Count()} x {group.Key}");
        Directory.CreateDirectory("/tmp/out");
        using var file = new StreamWriter($"/tmp/out/twins-{sim}-{first}-{seconds}.txt");
        file.WriteLine($"=== {sim}: {nights} nights from {first}, {seconds} s, {_looks} looks");
        foreach (var group in errors.GroupBy(error => error).OrderByDescending(group => group.Count())) file.WriteLine($"ERROR {group.Count()} x {group.Key}");
        foreach (var (key, (times, worst, examples)) in _found.OrderBy(one => one.Key.Contains(" less ") ? 1 : 0).ThenByDescending(one => one.Value.Times))
        {
            file.WriteLine($"{times,6} {key}  worst {worst:F1}");
            foreach (var (_, text) in examples.OrderByDescending(one => one.Off).Take(key.Contains(" less ") ? 1 : Whole("ZZ_EXAMPLES", 5))) file.WriteLine("           " + text);
        }
    }

    private string _night = "";
    private int _looks;
    private readonly Dictionary<string, (int Times, double Worst, List<(double Off, string Text)> Examples)> _found = [];

    private void Found(string key, double off, string example)
    {
        if (!_found.TryGetValue(key, out var known)) known = (0, 0, []);
        known.Examples.Add((off, example));
        if (known.Examples.Count > 40) known.Examples.RemoveAt(known.Examples.IndexOf(known.Examples.MinBy(one => one.Off)));
        _found[key] = (known.Times + 1, Math.Max(known.Worst, off), known.Examples);
    }

    /// <summary>The overlays of one app, painted twice a second.</summary>
    private sealed class Paper(RaceState race)
    {
        private readonly OverlayContext _context = new(race);
        private readonly FontSet _fonts = new([new BuiltInFonts()], BuiltInFonts.Family);
        private readonly IReadOnlyList<Overlay> _overlays = [.. AllOverlays.Create().Where(overlay => overlay.Spec.Id is not ("chat" or "heart" or "radar" or "inputs" or "rpm"))];
        public Dictionary<string, List<(int X, int Y, string Text)>> Texts { get; } = [];

        public void Paint()
        {
            Texts.Clear();
            if (!race.Live) return;
            foreach (var overlay in _overlays)
            {
                var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), race.Info, _fonts, 15);
                var (width, height) = overlay.Measure(_context, style);
                var list = new DisplayList();
                list.Begin(width, height, style.Background);
                if (overlay.HasData(_context)) overlay.Compose(_context, style, list);
                var texts = new List<(int, int, string)>();
                foreach (ref readonly var command in list.Commands)
                    if (command.Kind == DrawKind.Text) texts.Add((command.Align == TextAlign.Right ? command.Box.Right : command.Align == TextAlign.Center ? command.Box.X + (command.Box.Width / 2) : command.Box.X, (command.Box.Y + (command.Box.Height / 2)) / 6, list.TextOf(command).ToString()));
                Texts[overlay.Spec.Id] = texts;
            }
        }
    }

    private static double Number(string text)
    {
        double sum = 0, value = 0;
        var (digits, scale, seen) = (false, 0.0, false);
        foreach (var letter in text)
        {
            if (char.IsAsciiDigit(letter))
            {
                (digits, seen) = (true, true);
                if (scale > 0) (value, scale) = (value + ((letter - '0') * scale), scale / 10);
                else value = (value * 10) + (letter - '0');
            }
            else if (letter == '.' && digits && scale == 0) scale = 0.1;
            else if (letter == ':' && digits) (sum, value, scale) = ((sum + value) * 60, 0, 0);
            else if (digits) break;
        }
        return !seen ? double.NaN : (text.Contains('-') || text.Contains('\u2212') ? -1 : 1) * (sum + value);
    }

    private static string Shape(string text) => string.Concat(text.Select(letter => char.IsAsciiDigit(letter) ? '#' : letter)).Replace("##", "#").Replace("##", "#");

    /// <summary>What stands in the same place of both pictures.</summary>
    private void CompareTexts(Paper whole, Paper app, double time, string after, double since, string early)
    {
        _looks++;
        foreach (var (id, before) in whole.Texts)
        {
            if (!app.Texts.TryGetValue(id, out var now)) continue;
            foreach (var (x, y, text) in before)
            {
                var other = now.Find(one => one.X == x && one.Y == y).Text ?? "";
                if (other == text) continue;
                var early_ = id is "fuel" or "strategy" or "now" or "info" ? early : "";
                var (was, isNow) = (Number(text), Number(other));
                var label = before.Where(one => one.Y == y && one.X < x && double.IsNaN(Number(one.Text))).OrderBy(one => one.X).Select(one => one.Text).LastOrDefault() ?? $"x{x}";
                if (id is "standings" or "relative" or "map" or "sectors") label = $"x{x}";
                var example = $"{_night} at {time:F0} s, {since:F0} s after '{after}': '{text}' became '{other}'  [{string.Join('|', before.Where(one => one.Y == y).OrderBy(one => one.X).Select(one => one.Text))}] / [{string.Join('|', now.Where(one => one.Y == y).OrderBy(one => one.X).Select(one => one.Text))}]";
                if (double.IsNaN(was) && double.IsNaN(isNow)) Found($"{id,-10}{early_} WORDS   {label}: '{Shape(text)}' -> '{Shape(other)}'", 0, example);
                else if (double.IsNaN(isNow)) Found($"{id,-10}{early_} less    {label}: '{Shape(text)}' -> '{Shape(other)}'", 0, example);
                else if (double.IsNaN(was)) Found($"{id,-10}{early_} MORE    {label}: '{Shape(text)}' -> '{Shape(other)}'", 0, example);
                else if (Math.Abs(was - isNow) is var off && off > Math.Max(0.25, Math.Abs(was) * 0.03)) Found($"{id,-10}{early_} NUMBER  {label}: '{Shape(text)}'", off, example);
            }
            foreach (var (x, y, text) in now)
                if (!before.Exists(one => one.X == x && one.Y == y)) Found($"{id,-10} ONLY    x{x}: '{Shape(text)}'", 0, $"{_night} at {time:F0} s, {since:F0} s after '{after}': '{text}' stands only there");
        }
    }

    private void Night(Sim sim, int night, float seconds, List<string> diary)
    {
        var random = new Random(night);
        // The pretend LMU and rFactor 2 say that every race begins after a minute.
        var weather = new[] { DemoScript.Dry, DemoScript.Dry, DemoScript.Drying, DemoScript.RainBegins }[random.Next(4)].Weather.Select(one => one with { Time = one.Time * seconds / 3600 }).ToList();
        var race = new RaceSimulator(Small with { Sim = sim, Seed = night, RaceSeconds = seconds, Formation = sim == Sim.IRacing ? 20 : 60, FuelAtStart = 0.12f + (0.2f * random.NextSingle()), Weather = weather });
        var (truth, step) = (new Frame(), new[] { 0.05, 0.1, 0.2 }[random.Next(3)]);
        IStage calm = Make(), wild = Make();
        var clock = 5000.0;
        var time = new WallClock(() => clock);
        var (sleptAtTheEnd, wasOut) = (false, false);
        using var whole = new App(Path.Combine(_folder, $"{night}-whole"), calm.Reader, () => clock, time);
        Paper paper = null!, calmPaper = new(whole.Race);
        var (nextPaint, event_, eventEnd) = (0.0, "", 0.0);
        var app = Open();
        try
        {
            for (var events = 0; events < 9 && race.Time < seconds + 150; events++)
            {
                Go(random.Next(events == 0 ? 5 : 12, 150), Mood.Fine);
                var from = diary.Count;
                Event(random.Next(9));
                (event_, eventEnd) = (diary[from].Split(": ")[1], race.Time);
                foreach (var more in (int[])[10, 20, 60])
                {
                    Go(more, Mood.Fine);
                    CompareAll();
                }
            }
            while (race.Time < seconds + 100)
            {
                Go(60, Mood.Fine);
                CompareAll();
            }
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
            var fresh = new App(Path.Combine(_folder, $"{night}-app"), wild.NewReader(), () => clock, time);
            paper = new Paper(fresh.Race);
            return fresh;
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
                    wild.Restart();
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
                    // Of the first minute nothing is taken up, and so the sips of the formation lap are missing.
                    wasOut |= race.Time < 60;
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
                var paints = race.Time >= nextPaint;
                if (paints)
                {
                    calmPaper.Paint();
                    nextPaint = race.Time + 0.5;
                }
                if (mood == Mood.Gone) continue;
                if (mood != Mood.Hangs) wild.Show(truth, mood, random);
                app.Step();
                if (paints) paper.Paint();
            }
        }

        void CompareAll()
        {
            if (app.Race.Session.Settling || !app.Race.Live || !whole.Race.Live || !app.Race.Frame.Player.Driving || !whole.Race.Frame.Player.Driving) return;
            calmPaper.Paint();
            paper.Paint();
            CompareTexts(calmPaper, paper, race.Time, event_, race.Time - eventEnd, Math.Min(whole.Race.Fuel.LapsKnown, app.Race.Fuel.LapsKnown) < 2 ? " (early)" : "");
            if (Environment.GetEnvironmentVariable("ZZ_LAPS") is not null)
            {
                output.WriteLine($"{_night} at {race.Time:F0} s, {race.Time - eventEnd:F0} s after {event_}; diary: {string.Join("; ", diary)}");
                foreach (var state in (RaceState[])[whole.Race, app.Race])
                {
                    var me = state.Me;
                    output.WriteLine($"   level {state.Fuel.Level:F1} per lap {state.Fuel.PerLap:F2} known {state.Fuel.LapsKnown} last {state.Fuel.LastLap:F2} total {state.Finish.LapsTotal} safe {state.Finish.LapsTotalSafe} toadd {state.Fuel.ToAdd}  done {state.Frame.PlayerCar.LapsCompleted} frac {state.Frame.PlayerCar.LapFraction:F2}");
                    foreach (var lap in state.Laps[me].All) output.WriteLine($"      lap {lap.Number} {lap.Time:F2} fuel {lap.FuelUsed:F2} energy {lap.EnergyUsed:F2} {lap.Marks}");
                    for (var car = 0; car < state.Frame.CarCount; car++)
                        if (state.SameClass(car, me)) output.WriteLine($"      car {car}{(car == me ? " (me)" : "")}: place {state.Standings.PlaceOf(car)} net {state.Strategy.NetPosition} gap {state.Strategy.PlanOf(car).NetGap:F1} owes {state.Strategy.PlanOf(car).StopsOwed:F2} trust {state.Strategy.PlanOf(car).Trust} stops {state.Pits[car].Count} complete {state.Pits[car].Complete} stint {state.Pits[car].StintLaps} from {state.Pits[car].StintFrom} inlane {state.Pits[car].InLane} laps {state.Frame.Cars[car].LapsCompleted}+{state.Frame.Cars[car].LapFraction:F2} plan {string.Join(',', state.Strategy.Plan?.Stops.Select(stop => stop.Lap) ?? [])}");
                    output.WriteLine($"      truth: {string.Join(", ", Enumerable.Range(0, race.CarCount).Where(car => state.SameClass(car, me)).Select(car => $"car {car} fuel {race.Fuel(car):F1}"))}");
                }
            }
        }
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
        void Restart();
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

        public void Restart() => (_game, _rows) = (Make(), 0);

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

        /// <summary>It lives on as long as we hold it, also when the game that has made it is gone or runs again.</summary>
        private FakeIRacing? _open;

        public bool TryOpen() => (_open ??= _game.Exists ? _game : null) is not null;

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

        public void Restart() => _game.Running = true;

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
