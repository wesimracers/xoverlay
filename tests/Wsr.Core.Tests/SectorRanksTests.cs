using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>"In what sectors I am weaker than everyone, where I am ok or faster."</summary>
public sealed class SectorRanksTests
{
    /// <summary>Six cars with laps of a minute. The first one is his: quick in sector 1, slow in sector 2, like the others in sector 3.</summary>
    private static LapsStage Race(SessionKind kind = SessionKind.Race)
    {
        var stage = LapsStage.Started(6, kind: kind);
        stage.Info = stage.Info with { Version = 2, Track = stage.Info.Track with { SectorStarts = [0, 0.25f, 0.6f] } };
        return stage;
    }

    private static void Drive(LapsStage stage, double laps, float last = 1)
    {
        while (stage.Cars[0].Distance < laps)
            stage.Run(stage.Step, () => stage.Cars[0].Slower = (stage.Cars[0].Distance - Math.Floor(stage.Cars[0].Distance)) switch { < 0.25 => 0.97, < 0.6 => 1.03, _ => last });
    }

    [Fact]
    public void It_says_where_he_is_weak_even_and_strong()
    {
        var stage = Race();
        Drive(stage, 2.2);
        // One lap that counts is no answer.
        Assert.False(SectorRanks.Of(stage.Race, 0, 1).IsKnown);
        Drive(stage, 7.2);
        var ranks = Enumerable.Range(0, 3).Select(sector => SectorRanks.Of(stage.Race, 0, sector)).ToArray();
        Assert.Equal([1, -1, 0], ranks.Select(static rank => rank.Verdict));
        foreach (var (expected, rank) in (ReadOnlySpan<(float, SectorRank)>)[(-0.45f, ranks[0]), (0.63f, ranks[1]), (0, ranks[2])]) Assert.Equal(expected, rank.Lost, 0.06f);
        Assert.Equal((1, 6, 0), (ranks[0].Place, ranks[0].Cars, ranks[0].QuickestCar));
        Assert.Equal((6, 6), (ranks[1].Place, ranks[1].Cars));
        Assert.NotEqual(0, ranks[1].QuickestCar);

        // One lap behind somebody slow is not what he usually does.
        Drive(stage, 8.05, last: 1.05f);
        Assert.Equal(0, SectorRanks.Of(stage.Race, 0, 2).Verdict);
    }

    /// <summary>On slicks he is not compared with wets, and with fewer than four cars nobody is the middle.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Only_cars_on_the_same_kind_of_tyre_are_a_measure(int onWets, bool isKnown)
    {
        var stage = new LapsStage(6, at: -0.3);
        for (var car = 1; car <= onWets; car++) stage.Cars[car].Tyre = 'W';
        stage.Info = stage.Info with { Track = stage.Info.Track with { SectorStarts = [0, 0.25f, 0.6f] } };
        stage.Run(12);
        stage.Phase = SessionPhase.Racing;
        Drive(stage, 6.2);
        Assert.Equal((isKnown, 6 - onWets), (SectorRanks.Of(stage.Race, 0, 1).IsKnown, SectorRanks.Of(stage.Race, 0, 1).Cars));
    }

    /// <summary>In practice many roll to cool their tyres: there the best one counts, also a single one.</summary>
    [Fact]
    public void Outside_of_a_race_the_best_sector_counts()
    {
        var stage = Race(SessionKind.Practice);
        Drive(stage, 3.2);
        Drive(stage, 5.2, last: 1.2f);
        Assert.Equal([1, -1, 0], Enumerable.Range(0, 3).Select(sector => SectorRanks.Of(stage.Race, 0, sector).Verdict));
    }
}
