using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>A simulated race, written into iRacing's memory row by row, read by our reader and followed by the race state: the whole way of the numbers without Windows and without a game.</summary>
internal sealed class IRacingEvening
{
    /// <summary>Few cars: enough for most tests, and quick.</summary>
    private static readonly DemoScript Usual = new() { Field = [(DemoScript.Gtp, 6), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)] };

    public IRacingEvening(DemoScript? script = null, FakeIRacing? game = null, ICarLibrary? cars = null)
    {
        Simulator = new RaceSimulator(script ?? Usual);
        Game = game ?? new FakeIRacing();
        Reader = new IRacingReader(Game, cars ?? NoCars.Instance, RunAtOnce.Instance);
        Info = Simulator.Info;
        Game.LapMetres = Info.Track.LengthMetres;
    }

    public RaceSimulator Simulator { get; }
    public FakeIRacing Game { get; }
    public IRacingReader Reader { get; }
    public RaceState Race { get; } = new(NoKnowledge.Instance);
    /// <summary>What really happened, as the simulator says it.</summary>
    public Frame Truth { get; } = new();
    /// <summary>What arrived.</summary>
    public Frame Frame { get; } = new();
    /// <summary>What the text of the game is made from.</summary>
    public RaceInfo Info { get; set; }
    /// <summary>Written into every row after the truth.</summary>
    public Action<FakeIRacing>? Also { get; set; }

    /// <summary>The text as the game would write it now.</summary>
    public string Text(int session = 0, bool results = true) => FakeIRacing.Describe(Info, Truth, Truth.PlayerIndex, session: session, results: results);

    /// <summary>One row of the game and one reading.</summary>
    public ReadResult Step(double seconds = 1 / 60.0, Action<Frame>? change = null)
    {
        Simulator.Step(seconds, Truth);
        change?.Invoke(Truth);
        Game.Take(Truth, Also);
        if (Game.TextNumber == 0) Game.WriteText(Text());
        Game.Publish();
        return Read();
    }

    public ReadResult Read()
    {
        var result = Reader.Read(Frame);
        if (result != ReadResult.Fresh) return result;
        Frame.Clock = Frame.SessionTime;
        Race.Update(Frame, Reader.Info);
        return result;
    }

    /// <summary>Lets the race run to this moment before anybody looks.</summary>
    public IRacingEvening StartAt(double time)
    {
        Simulator.RunUntil(time, 0.25, Truth, _ => { });
        Wait(5);
        return this;
    }

    /// <summary>Plays until this moment of the session and reads every row.</summary>
    public IRacingEvening Until(double time, double step = 1 / 60.0, Action? each = null)
    {
        while (Simulator.Time < time)
            if (Step(step) == ReadResult.Fresh) each?.Invoke();
        return this;
    }

    /// <summary>Rows without any news but the clock.</summary>
    public ReadResult Wait(int rows, Action<Frame>? change = null)
    {
        var last = ReadResult.Nothing;
        for (var i = 0; i < rows; i++) last = Step(change: change);
        return last;
    }
}

/// <summary>A library with the cars a test needs.</summary>
internal sealed class SomeCars(params CarFacts[] cars) : ICarLibrary
{
    public CarFacts? Find(string carPath) => cars.FirstOrDefault(car => car.Paths.Contains(carPath));
}
