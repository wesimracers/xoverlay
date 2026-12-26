using Wsr.Core.Race;
using Wsr.Core.Ui.Pages;

namespace Wsr.Tests;

/// <summary>What stands behind the page "Target lap": laps that were found, and an invented driver who has driven against one of them.</summary>
internal static class TargetPages
{
    private static readonly DateOnly December = new(2026, 12, 8);
    public static readonly TargetChoice
        Coach = new("coach", TargetSource.LapFile, "Coach Example", "100001_testcar.blap", 0, December, Bought: true),
        Other = new("other", TargetSource.LapFile, "Another Example", "100002_testcar.blap", 0, new DateOnly(2026, 9, 2), Bought: true),
        Own = new("own", TargetSource.OwnBest, "", "", 0, null, Bought: false);

    /// <summary>The faults of the invented driver: too early on the brake, too slow in the middle, too late on the throttle, a gear too low.</summary>
    private static TargetTurn[] Driver()
    {
        var turns = TargetStage.AtTheLimit(1.03f);
        turns[0] = turns[0] with { Brakes = turns[0].Brakes - 14 };
        turns[2] = turns[2] with { Slowest = turns[2].Slowest - 2.2f };
        turns[6] = turns[6] with { Throttle = turns[6].Throttle + 22 };
        return turns;
    }

    /// <param name="laps">That the driver has done. None = the target alone.</param>
    /// <param name="bought">The target is somebody else's.</param>
    /// <param name="target">False = there is no lap to drive against.</param>
    public static TargetWatch Watch(int laps, bool bought = true, bool target = true)
    {
        var (stage, luck) = (new TargetStage(perSecond: 20), new Random(7));
        var watch = new TargetWatch(work => work(stage.Race));
        var best = TargetStage.Lap(TargetStage.AtTheLimit());
        if (target) stage.Race.Target.Choose(new TargetLap(best.Length, best.Seconds.ToArray(), best.Throttle.ToArray(), best.Brake.ToArray(), best.Gear.ToArray()) { Speed = best.Speed, Source = bought ? TargetSource.LapFile : TargetSource.OwnBest, Bought = bought });
        for (var lap = 0; lap < Math.Max(1, laps); lap++) stage.Drive(TargetStage.Lap(TargetStage.Human(Driver(), luck, 0.6f), 1.03f), each: _ => watch.Follow(stage.Race));
        return watch;
    }

    public static StandInLaps Found(TargetWatch watch, params TargetChoice[] laps)
    {
        var time = watch.Now.Lap?.Time ?? 90;
        TargetChoice[] timed = [.. laps.Select((lap, i) => lap with { Time = time + (i * 0.412f) })];
        return new StandInLaps { Fitting = timed, Now = timed.FirstOrDefault() };
    }
}

internal sealed class StandInLaps : ITargetLaps
{
    public IReadOnlyList<TargetChoice> Fitting { get; set; } = [];
    public TargetChoice? Now { get; set; }
    public string Problem { get; set; } = "";
    public List<string> Added { get; } = [];
    public int Looks { get; private set; }
    public void Look() => Looks++;
    public void Add(string file) => Added.Add(file);
}

internal sealed class StandInCues : ICueDesk
{
    public string Problem { get; set; } = "";
    public string Speaker { get; set; } = "desk";
    public int UsualDelay { get; set; } = 15;
    /// <summary>What <see cref="LetMeHear"/> answers.</summary>
    public double Heard { get; set; } = double.NegativeInfinity;
    public int Plays { get; private set; }

    public double LetMeHear()
    {
        Plays++;
        return Heard;
    }
}
