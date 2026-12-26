using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>
/// The whole way of an order for the stop, from the words of the driver over the engineer, the desk and iRacing's official messages into the memory
/// of a pretend iRacing, and from there back to "set". Nothing in between is a stand-in but the voice and the ears.
/// </summary>
internal sealed class StopStage : IPitCommands, IDisposable
{
    /// <summary>Seconds between two rows of the game.</summary>
    private const double Row = 0.05;
    private readonly RaceSimulator _simulator;
    private readonly IRacingReader _reader;
    private readonly Frame _truth = new(), _frame = new();
    /// <summary>Whoever waits for the next row.</summary>
    private readonly Queue<TaskCompletionSource> _waiting = new();
    private readonly PitDesk _desk;
    private RaceInfo _read = RaceInfo.Empty, _info = RaceInfo.Empty;

    /// <param name="knowledge">What he knows of this track and of the car. Left out: nothing, and so nobody can say how much fuel it takes.</param>
    public StopStage(Action<AppSettings>? set = null, IKnowledge? knowledge = null, double at = 260)
    {
        // Whoever waits for a row goes on at once, on this thread, and not some time on another one.
        SynchronizationContext.SetSynchronizationContext(null);
        _simulator = new RaceSimulator(DirectorRace.Calm);
        _reader = new IRacingReader(Game, NoCars.Instance, RunAtOnce.Instance);
        Game.LapMetres = _simulator.Info.Track.LengthMetres;
        Settings.Engineer.On = true;
        set?.Invoke(Settings);
        Race = new RaceState(knowledge ?? NoKnowledge.Instance);
        Planted.Silence(Race);
        _desk = new PitDesk(this, () => Race.Now);
        Director = new Director(Line, _desk, () => Settings) { Hears = true };
        _simulator.RunUntil(at, 0.25, _truth, _ => { });
        // Somebody has set the stop before: everything is on, and thirty litres.
        (Game.PitServices, Game.PitFuel) = (0x7F, 30);
        Live(9);
        Game.Received.Clear();
    }

    public AppSettings Settings { get; } = new();
    public FakeIRacing Game { get; } = new();
    public RaceState Race { get; }
    public StageLine Line { get; } = new();
    public Director Director { get; }
    public IPitDesk Desk => _desk;
    public bool Supported { get; set; } = true;
    /// <summary>Has the last word on what the game shows, and on what the modules make of it.</summary>
    public Action<Frame>? Truth { get; set; }
    public Action<RaceState>? Modules { get; set; }

    public IEnumerable<string> Said => Line.Heard.Select(heard => heard.Call.Name);
    /// <summary>All he wanted to say and what became of it, for the message of a test that fails.</summary>
    public string Story() => string.Join("\n", Director.Calls.All.Select(remark => $"{remark.Clock:0.0} lap {remark.Lap} {remark.Call} {remark.Fate} {remark.Why} \"{remark.Text}\"")
        .Concat(Line.Heard.Select(heard => $"{heard.From:0.0} {heard.Call.Name} \"{heard.Text}\"")).Append($"now {Race.Now:0.0}, lap {(Race.Me < 0 ? -1 : Race.Frame.PlayerCar.Lap)}"));
    public string LastText => Line.Heard is [.., var last] ? last.Text : "";

    public Task<PitOrderResult> SendAsync(PitOrder order, CancellationToken stop) =>
        new PitDialog(order.FuelLitres, order.Services, order.TyreIndex, () => Task.FromResult(PitState.Of(Race)), Game.Receive, () =>
        {
            var row = new TaskCompletionSource();
            _waiting.Enqueue(row);
            return row.Task;
        }, order.About).RunAsync(stop);

    public void Live(double seconds)
    {
        for (var left = seconds; left > 0; left -= Row)
        {
            _simulator.Step(Row, _truth);
            _truth.Player.Beside = SideBySide.Clear;
            Truth?.Invoke(_truth);
            Game.Take(_truth);
            if (Game.TextNumber == 0) Game.WriteText(FakeIRacing.Describe(_simulator.Info, _truth, _truth.PlayerIndex, session: 0, results: true));
            Game.Publish();
            if (_reader.Read(_frame) != ReadResult.Fresh) continue;
            _frame.Clock = _frame.SessionTime;
            // Under the name that the track has in our races.
            if (!ReferenceEquals(_read, _reader.Info)) (_read, _info) = (_reader.Info, _reader.Info with { Track = _reader.Info.Track with { Key = _simulator.Info.Track.Key } });
            Race.Update(_frame, _info);
            Modules?.Invoke(Race);
            for (var count = _waiting.Count; count > 0; count--) _waiting.Dequeue().SetResult();
            Line.Step(Race.Now);
            _desk.Watch(Race);
            Director.Watch(Race);
        }
    }

    /// <summary>The next session of the event begins, a second one of the same kind.</summary>
    public void NextSession()
    {
        var info = _simulator.Info with { Sessions = [.. _simulator.Info.Sessions, _simulator.Info.Sessions[0] with { Index = 1 }] };
        Truth = static frame => frame.SessionIndex = 1;
        Game.WriteText(FakeIRacing.Describe(info, _truth, _truth.PlayerIndex, session: 1, results: true));
        Live(1);
    }

    public bool Until(Func<bool> reached, double atMost = 30)
    {
        for (var left = atMost; left > 0 && !reached(); left -= Row) Live(Row);
        return reached();
    }

    /// <summary>He presses the button, says it, and lets go. A moment later it is understood.</summary>
    /// <param name="certainty">Of the ears, 1 = he was heard clearly.</param>
    public bool Tell(string words, bool isSure = true, double thinks = 0.5)
    {
        Director.BeginsToSpeak(Race);
        Line.Stop();
        Line.Listening = true;
        Live(0.4 + (0.3 * words.Split(' ').Length) + thinks);
        Line.Listening = false;
        return Director.Handle(Hearing.Understand(words, Languages.Parse(Settings.Engineer.Language), []) with { IsSure = isSure }, Race);
    }

    /// <summary>He says it and hears the answer to its end.</summary>
    public string Ask(string words, bool isSure = true)
    {
        Assert.True(Tell(words, isSure), $"\"{words}\" is not for him");
        return Answer(words);
    }

    /// <summary>The press breaks off before he has said a word. He hears the answer to its end.</summary>
    public string Touch()
    {
        Director.BeginsToSpeak(Race);
        Line.Stop();
        Line.Listening = true;
        Live(0.2);
        Line.Listening = false;
        Assert.True(Director.Handle(new AppCommand(CommandKind.Talk), Race, tapped: true));
        return Answer("a touch");
    }

    private string Answer(string words)
    {
        var before = Line.Heard.Count;
        Assert.True(Until(() => Line.Heard.Count > before && Line.State == LineState.Silent, 15), $"No answer to \"{words}\"");
        return LastText;
    }

    /// <summary>He orders it, says yes, and the game has it.</summary>
    public string Order(string words, string yes = "Yes")
    {
        var answer = Ask(words);
        Assert.Equal(PitDeskState.Waiting, Desk.State);
        Ask(yes);
        return answer;
    }

    public void Dispose() => _desk.Dispose();
}
