using System.Buffers.Binary;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>Nights on which the games themselves go mad: whatever they write, nothing falls over. More and longer ones: WSR_NIGHTS=500, beginning with WSR_NIGHT=1000.</summary>
public sealed class RaceNightTests : IDisposable
{
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1, Formation = 20, RaceSeconds = 500, FuelAtStart = 0.2f };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Whatever_stands_in_the_memory_of_a_game_nothing_falls_over(Sim sim)
    {
        var (nights, seconds) = Environment.GetEnvironmentVariable("WSR_NIGHTS") is { } many ? (int.Parse(many), 560) : (1, 150);
        var first = int.Parse(Environment.GetEnvironmentVariable("WSR_NIGHT") ?? "1");
        var faults = new Dictionary<string, int>();
        for (var night = first; night < first + nights; night++) Night(sim, night, seconds, faults);
        Assert.True(faults.Count == 0, string.Join("\n\n", faults.OrderByDescending(fault => fault.Value).Select(fault => $"{fault.Value} x {fault.Key}")));
    }

    private void Night(Sim sim, int night, double seconds, Dictionary<string, int> faults)
    {
        var (random, me) = (new Random(night), Environment.CurrentManagedThreadId);
        void Hear(Exception error)
        {
            if (Environment.CurrentManagedThreadId != me) return;
            var key = $"{error.GetType().Name}: {error.Message}\n{string.Join('\n', (error.StackTrace ?? "").Split('\n').Take(6))}";
            faults[key] = faults.GetValueOrDefault(key) + 1;
        }
        Log.Failed += Hear;
        try
        {
            var folder = Path.Combine(_folder, $"{sim}-{night}");
            using var memory = new RaceMemory(folder, RunAtOnce.Instance);
            memory.Apply(new AppSettings());
            var (simulator, truth, frame) = (new RaceSimulator(Small with { Sim = sim, Seed = night }), new Frame(), new Frame());
            var race = new RaceState(memory.Recorder.Listen(memory.Knowledge));
            using IMadGame game = sim == Sim.IRacing ? new MadIRacing(simulator) : new MadEngine(sim, simulator);
            var overlays = AllOverlays.Create();
            var context = new OverlayContext(race);
            var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
            using var surface = new Surface(1200, 900);
            var (steps, step) = (0, new[] { 1 / 60.0, 0.05, 0.1 }[random.Next(3)]);
            while (simulator.Time < seconds)
            {
                simulator.Step(step, truth);
                game.Show(truth, steps, step);
                if (random.Next(12) == 0) game.Spoil(random);
                ReadResult read;
                try
                {
                    read = game.Reader.Read(frame);
                }
                catch (Exception error)
                {
                    Hear(error);
                    continue;
                }
                if (read == ReadResult.Fresh)
                {
                    frame.Clock = simulator.Time;
                    memory.Before(race, frame, game.Reader.Info);
                    race.Update(frame, game.Reader.Info);
                    memory.After(race);
                }
                if (++steps % 37 != 0 || !race.Live) continue;
                foreach (var overlay in overlays)
                {
                    try
                    {
                        var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), race.Info, fonts, 15);
                        var (width, height) = overlay.Measure(context, style);
                        var list = new DisplayList();
                        list.Begin(width, height, style.Background);
                        overlay.Compose(context, style, list);
                        Painter.PaintAll(surface, list, fonts);
                    }
                    catch (Exception error)
                    {
                        Hear(error);
                    }
                }
            }
            race.End();
        }
        finally
        {
            Log.Failed -= Hear;
        }
    }

    private interface IMadGame : IDisposable
    {
        IGameReader Reader { get; }

        void Show(Frame truth, int step, double seconds);

        void Spoil(Random random);
    }

    private sealed class MadIRacing(RaceSimulator race) : IMadGame
    {
        private const int HeaderSize = 112, TextRoom = 524_288, VarSize = 144;
        private readonly FakeIRacing _game = new() { LapMetres = race.Info.Track.LengthMetres };
        /// <summary>What was overwritten, what stood there, and for how many more rows it stays.</summary>
        private readonly List<(int At, int Good, int Odd, int Rows)> _patches = [];

        public IGameReader Reader => field ??= new IRacingReader(_game, NoCars.Instance, RunAtOnce.Instance);

        public void Show(Frame truth, int step, double seconds)
        {
            for (var i = _patches.Count - 1; i >= 0; i--) Put(_patches[i].At, _patches[i].Good);
            _game.Take(truth);
            if (step % 40 == 0) _game.WriteText(FakeIRacing.Describe(race.Info, truth, truth.PlayerIndex));
            _game.Publish();
            for (var i = _patches.Count - 1; i >= 0; i--)
            {
                var patch = _patches[i] with { Rows = _patches[i].Rows - 1 };
                if (patch.Rows <= 0) _patches.RemoveAt(i);
                else (_patches[i], _) = (patch, Put(patch.At, patch.Odd));
            }
        }

        private int Put(int at, int value)
        {
            var place = _game.Block.AsSpan(at);
            var before = BinaryPrimitives.ReadInt32LittleEndian(place);
            BinaryPrimitives.WriteInt32LittleEndian(place, value);
            return before;
        }

        public void Spoil(Random random)
        {
            const int list = HeaderSize + TextRoom;
            for (var i = random.Next(1, 5); i > 0; i--)
            {
                var kind = random.Next(5);
                if (kind == 2)
                {
                    random.NextBytes(_game.Block.AsSpan(HeaderSize + random.Next(30_000), random.Next(1, 200)));
                    _game.RaiseTextNumber();
                    continue;
                }
                // The head, the list of variables, or numbers in the newest row.
                var at = kind == 0 ? random.Next(1, 28) * 4 : kind == 1 ? list + (random.Next(150) * VarSize) + (random.Next(4) * 4)
                    : BinaryPrimitives.ReadInt32LittleEndian(_game.Block.AsSpan(48 + (_game.Block[44] % 4 * 16) + 4)) + random.Next(8000);
                if (at < 0 || at > _game.Block.Length - 4 || _patches.Exists(patch => Math.Abs(patch.At - at) < 4)) continue;
                var odd = kind < 3 || random.Next(2) == 0 ? new[] { 0, -1, 1, int.MaxValue, int.MinValue, 100_000_000, random.Next(), random.Next(2000), -random.Next(2000) }[random.Next(9)]
                    : BitConverter.SingleToInt32Bits(new[] { 0, -1, float.NaN, float.PositiveInfinity, 1e30f, -1e30f, 1e9f, 0.5f }[random.Next(8)]);
                _patches.Add((at, Put(at, odd), odd, kind < 2 ? random.Next(1, 90) : 1));
            }
        }

        public void Dispose() => _game.Dispose();
    }

    private sealed class MadEngine(Sim sim, RaceSimulator race) : IMadGame
    {
        private readonly FakeGame _game = new(sim) { Track = race.Info.Track.Name };

        public IGameReader Reader => _game.Reader;

        public void Show(Frame truth, int step, double seconds)
        {
            _game.Now += seconds;
            _game.Show(race, truth);
            if (step % Math.Max(1, (int)(0.2 / seconds)) == 0) _game.WriteTiming();
            _game.WriteInstruments();
        }

        public void Spoil(Random random) => _game.Spoil(random);

        public void Dispose() => _game.Reader.Dispose();
    }
}
