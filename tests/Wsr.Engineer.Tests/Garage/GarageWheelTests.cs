using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Engineer.Tests.GarageTests;

/// <summary>Practice on his own account: too much steering in the same corner, and clicks that bring nothing.</summary>
public sealed class GarageWheelTests
{
    private const int Hairpin = 5;

    /// <summary>He turns the wheel too far in one corner, as long as "does" says so. Slip angles themselves are tested in the core.</summary>
    private static GarageStage Practice(Func<int, bool> does, SessionKind kind = SessionKind.Practice)
    {
        var stage = new GarageStage(GarageSetups.Gt3(), kind: kind, set: settings => settings.Engineer.TalkLevel = Wsr.Core.Settings.TalkLevel.Normal);
        IReadOnlyList<CornerPass> planted = [];
        stage.Modules = race =>
        {
            if (race.Driving.LastPasses.Count == 0 || ReferenceEquals(race.Driving.LastPasses, planted)) return;
            planted = [.. race.Driving.LastPasses.Select(pass => pass.Corner == Hairpin && does(pass.Lap) ? pass with { FrontOverSlip = 0.6f, FrontOverAngle = 3 } : pass with { FrontOverSlip = 0 })];
            Planted.Set(race.Driving, nameof(DrivingAnalysis.LastPasses), planted);
        };
        stage.GoOut();
        return stage;
    }

    [Fact]
    public void Too_much_steering_in_the_same_corner_is_said_right_after_it_and_when_it_is_gone_too()
    {
        var stage = Practice(does: lap => lap <= 7);
        stage.Live(1500);
        var told = Assert.Single(stage.Line.Heard, heard => heard.Call.Name == "wheel.too-much");
        Assert.Equal("Three degrees too much steering in turn five.", told.Text);
        var praised = Assert.Single(stage.Line.Heard, heard => heard.Call.Name == "wheel.better");
        Assert.True(praised.From > told.From);
    }

    [Fact]
    public void A_corner_that_went_wrong_twice_is_no_habit()
    {
        var stage = Practice(does: lap => lap is 3 or 6);
        stage.Live(1300);
        Assert.DoesNotContain("wheel.too-much", stage.Said);
    }

    [Fact]
    public void In_a_race_nobody_hears_about_his_hands()
    {
        var stage = Practice(does: _ => true, SessionKind.Race);
        stage.Live(1100);
        Assert.DoesNotContain("wheel.too-much", stage.Said);
    }

    [Fact]
    public void Did_that_help_is_answered_from_the_laps_before_and_after_the_click()
    {
        var stage = new GarageStage(GarageSetups.Gt3(), kind: SessionKind.Practice) { Truth = _ => new CarTruth(0) };
        stage.GoOut();
        stage.Live(60);
        Assert.True(stage.Tell("Did that help?"));
        stage.Live(6);
        Assert.Equal("You haven't touched anything in the cockpit yet.", stage.Line.Heard[^1].Text);
    }
}
