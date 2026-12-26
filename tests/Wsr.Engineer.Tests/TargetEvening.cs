using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>A word about one corner: which one, by our own count, and what he says the driver does there and shall do.</summary>
internal sealed record CornerTalk(double From, double Until, string Text, Call Call)
{
    public int Turn => Fact("tip.corner").Where.Turn;
    public string Does => Fact("tip.is").Text ?? "";
    public string Shall => Fact("tip.do").Text ?? "";
    /// <summary>It went wrong once: nothing to work on.</summary>
    public bool IsSlip => Fact("tip.slip").Text == "yes";
    public float Of(string path) => Call.Facts.Facts.Any(fact => fact.Path == path) ? Fact(path).Value : float.NaN;

    private Fact Fact(string path) => Call.Facts.Facts.FirstOrDefault(fact => fact.Path == path);
}

/// <summary>The same road, but its line lies so many metres further on: then the first corner comes right behind it.</summary>
internal sealed class OtherLine(float metres)
{
    private double _crossed = double.NaN;
    private float _before = float.NaN, _time = float.NaN, _best = float.NaN;
    private int _laps;

    /// <summary>What the game shows there.</summary>
    public void Move(Frame frame)
    {
        const double timeComes = 1.6;
        ref var car = ref frame.Cars[0];
        var place = Math.Min(LapPlace.Within(car.LapFraction - (metres / TargetStage.Length)), 0.9999999f);
        if (place < _before - 0.5f)
        {
            if (!double.IsNaN(_crossed)) _time = (float)(frame.SessionTime - _crossed);
            (_laps, _crossed, _best) = (_laps + 1, frame.SessionTime, float.MinNumber(_best, _time));
        }
        _before = place;
        (car.LapFraction, car.LapsCompleted, car.Lap) = (place, _laps, _laps + 1);
        (car.LastLap, car.BestLap) = frame.SessionTime - _crossed > timeComes ? (_time, _best) : (float.NaN, float.NaN);
    }
}

/// <summary>A practice on the invented circuit, with its corners numbered as we count them, and the engineer beside it.</summary>
internal sealed class Evening
{
    private readonly TargetStage _stage;
    private readonly Random _luck = new(1);
    private readonly bool _hasNumbers;

    /// <param name="hasNumbers">False = nobody knows a number, as in a mod.</param>
    /// <param name="turns">So many the game counts, 0 = it does not say.</param>
    public Evening(TargetLap? target = null, Action<AppSettings>? set = null, SessionKind kind = SessionKind.Practice, bool hasNumbers = true, int turns = 0)
    {
        _hasNumbers = hasNumbers;
        _stage = new TargetStage(perSecond: 20, change: info => info with { Track = info.Track with { TurnCount = turns }, Sessions = [new SessionItem(0, kind, "Session", double.NaN, -1)] });
        Settings.Engineer.TalkLevel = TalkLevel.Talkative;
        set?.Invoke(Settings);
        Race.Settings = Settings.Race;
        Race.Target.Choose(target);
        Director = new Director(Line, new StageDesk(), () => Settings);
    }

    public AppSettings Settings { get; } = new();
    public StageLine Line { get; } = new();
    public Director Director { get; }
    public RaceState Race => _stage.Race;
    /// <summary>After the engineer has looked.</summary>
    public Action? Then { get; set; }
    /// <summary>What the game shows otherwise.</summary>
    public Action<Frame> Game { set => _stage.Edit = value; }
    /// <summary>What the race model says otherwise.</summary>
    public Action? Model { get; set; }
    /// <summary>What he has said on his own about one corner.</summary>
    public IEnumerable<CornerTalk> Coached => Line.Heard.Where(heard => heard.Call.Facts.Facts.Any(fact => fact.Path == "tip.corner")).Select(heard => new CornerTalk(heard.From, heard.Until, heard.Text, heard.Call));

    public IEnumerable<(double From, double Until, string Text, Call Call)> Said(string call) => Line.Heard.Where(heard => heard.Call.Name == call);

    /// <param name="spread">See <see cref="TargetStage.Human"/>.</param>
    public Evening Drive(TargetTurn[] driver, int laps, float spread = 0.3f, float weight = 1)
    {
        for (var lap = 0; lap < laps; lap++) _stage.Drive(TargetStage.Lap(TargetStage.Human(driver, _luck, spread), weight), each: _ => Look());
        return this;
    }

    private void Look()
    {
        // An invented circuit has no official numbers.
        var corners = Race.Track.Corners;
        if (_hasNumbers && corners.Count > 0 && corners[0].Official == 0) Planted.Set<IReadOnlyList<Corner>>(Race.Track, nameof(TrackModel.Corners), [.. corners.Select(corner => corner with { Official = corner.Number })]);
        Line.Step(Race.Now);
        Model?.Invoke();
        Director.Watch(Race);
        Then?.Invoke();
    }

    /// <summary>What the engineer says to it while the driver stands.</summary>
    public string Tell(string words, Language language = Language.English)
    {
        var before = Line.Heard.Count;
        Assert.True(Director.Handle(Hearing.Understand(words, language, []), Race), words);
        for (var end = Race.Now + 20; Race.Now < end && Line.Heard.Count == before;) Drive(TargetStage.AtTheLimit(), 1);
        return Line.Heard.Count > before ? Line.Heard[before].Text : "";
    }

    /// <summary>He asks and hears the answer.</summary>
    public string Ask(string question, Language language = Language.English) => Answer(question, language).Text;

    public (double From, double Until, string Text, Call Call) Answer(string question, Language language = Language.English)
    {
        Assert.True(Director.Handle(Hearing.Understand(question, language, []), Race), question);
        var before = Line.Heard.Count;
        for (var end = Race.Now + 30; Race.Now < end && Line.Heard.Skip(before).All(heard => !heard.Call.Name.StartsWith("answer.", StringComparison.Ordinal));) Drive(TargetStage.AtTheLimit(), 1);
        return Line.Heard[before..].First(heard => heard.Call.Name.StartsWith("answer.", StringComparison.Ordinal));
    }
}
