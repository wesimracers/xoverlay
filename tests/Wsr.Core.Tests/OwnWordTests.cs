using Wsr.Core.Knowledge;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;
using static Wsr.Core.Tests.SetupStage;

namespace Wsr.Core.Tests;

/// <summary>What the driver's own words for his car mean: how they are kept, and where he sees, writes and removes them.</summary>
public sealed class OwnWordTests : WithFolder
{
    private KnowledgeStore Open() => new(_folder, RunAtOnce.Instance);

    private static SetupLab LabOn(IKnowledge knowledge) => new(knowledge, new StageCars(Facts), RunAtOnce.Instance);

    [Fact]
    public void A_word_is_there_on_the_next_evening_and_gone_when_everything_is_erased()
    {
        var store = Open();
        var lab = LabOn(store);
        lab.LearnWord(" Sleepy ", Feeling.NoGrip, FeelingPhase.Exit);
        lab.UseWord("sleepy");
        Assert.Equal([new OwnWord("sleepy", Feeling.NoGrip, FeelingPhase.Exit, 1)], LabOn(Open()).Words);
        store.Erase();
        Assert.Empty(lab.Words);
        // What comes afterwards is kept, and nothing from before with it.
        lab.LearnWord("nervosa", Feeling.Snappy, FeelingPhase.Everywhere);
        Assert.Equal(["nervosa"], LabOn(Open()).Words.Select(word => word.Word));
    }

    [Fact]
    public void Another_meaning_takes_the_place_of_the_first_and_is_new_again()
    {
        var lab = LabOn(Open());
        lab.LearnWord("sleepy", Feeling.SlowToReact, FeelingPhase.Entry);
        lab.UseWord("sleepy");
        lab.LearnWord("sleepy", Feeling.NoGrip, FeelingPhase.Everywhere);
        Assert.Equal([new OwnWord("sleepy", Feeling.NoGrip, FeelingPhase.Everywhere, 0)], lab.Words);
        // "Better" is an answer and nothing that a car does.
        foreach (var feeling in new[] { Feeling.Better, Feeling.Same, Feeling.Worse, Feeling.Good }) lab.LearnWord("fine", feeling, FeelingPhase.Everywhere);
        lab.LearnWord(" ... ", Feeling.NoGrip, FeelingPhase.Everywhere);
        Assert.Single(lab.Words);
        lab.ForgetWord("sleepy");
        Assert.Empty(lab.Words);
    }

    [Fact]
    public void There_are_forty_at_most_and_the_least_used_one_makes_room()
    {
        var lab = LabOn(Open());
        for (var i = 1; i <= 40; i++) lab.LearnWord($"word {i}", Feeling.NoGrip, FeelingPhase.Everywhere);
        foreach (var word in lab.Words.Where(word => word.Word != "word 7").ToList()) lab.UseWord(word.Word);
        lab.LearnWord("new", Feeling.Oversteer, FeelingPhase.Everywhere);
        Assert.Equal(40, lab.Words.Count);
        Assert.DoesNotContain(lab.Words, word => word.Word == "word 7");
        // The newest one has not been used either, and it stays when the next one comes only if another is older.
        Assert.Equal("new", lab.Words[^1].Word);
    }

    [Fact]
    public void Whoever_keeps_nothing_is_understood_until_the_app_ends()
    {
        var store = Open();
        store.Learning = false;
        var lab = LabOn(store);
        lab.LearnWord("sleepy", Feeling.NoGrip, FeelingPhase.Everywhere);
        lab.LearnWord("nervosa", Feeling.Snappy, FeelingPhase.Everywhere);
        Assert.Equal(["sleepy", "nervosa"], lab.Words.Select(word => word.Word));
        Assert.Empty(LabOn(Open()).Words);
    }

    [Fact]
    public void Against_no_grip_at_all_there_is_more_wing_and_a_softer_car()
    {
        var ideas = Recipes.Propose(Gt3(), Facts, Feeling.NoGrip, FeelingPhase.Everywhere);
        Assert.Equal("rear-wing", ideas[0].SettingId);
        Assert.All(ideas, idea => Assert.Equal(idea.SettingId == "rear-wing", idea.Changes[0].Words.Contains("more", StringComparison.Ordinal) || idea.Changes[0].Words.Contains("up", StringComparison.Ordinal)));
        Assert.True(ideas.Count > 1, string.Join(", ", ideas.Select(idea => idea.Name)));
    }

    /// <summary>"It snaps on the kerbs" had led to a lower rear: that touches them even more. iRacing's manuals name the damping of quick moves.</summary>
    [Theory]
    [InlineData(Feeling.Snappy, "rear")]
    [InlineData(Feeling.Oversteer, "rear")]
    [InlineData(Feeling.Understeer, "front")]
    public void Against_kerbs_the_end_that_jumps_gets_softer(Feeling complaint, string end)
    {
        SettingFacts Clicks(string id) => new(id, id, Direction.HigherIsMore, default, 1, 0, 11, float.NaN, "");
        var (car, sheet) = (Facts with { Settings = [.. Facts.Settings, Clicks("front-fast-bump"), Clicks("rear-fast-bump")] }, Gt3(changes: ("Dampers/RearDampers/HighSpeedCompressionDamping", "5 clicks")));
        var ideas = Recipes.Propose(sheet, car, complaint, FeelingPhase.Kerbs);
        Assert.Equal([$"{end}-fast-bump", $"{end}-bar", $"{end}-spring"], ideas.Select(idea => idea.SettingId));
        Assert.Equal(("5 clicks", "2 clicks"), (ideas[0].Changes[0].From, ideas[0].Changes[0].To));
        Assert.True(SetupReader.Number(ideas[2].Changes[0].To).Number < SetupReader.Number(ideas[2].Changes[0].From).Number);
        // The bar of this car has its numbers the other way round in front: softer is up there.
        Assert.Equal(end == "front", ideas[1].Up > 0);
        // Where nobody knows which way the clicks count, they are left out. And everywhere else it is the balance, as before.
        Assert.Equal([$"{end}-bar", $"{end}-spring"], Recipes.Propose(sheet, Facts, complaint, FeelingPhase.Kerbs).Select(idea => idea.SettingId));
        Assert.DoesNotContain("fast-bump", Recipes.Propose(sheet, car, complaint, FeelingPhase.Exit)[0].SettingId, StringComparison.Ordinal);
    }

    /// <summary>"It pushes in the slow corners" had led to less wing first: there is hardly any downforce there that could be moved.</summary>
    [Theory]
    [InlineData(Feeling.Understeer)]
    [InlineData(Feeling.Oversteer)]
    [InlineData(Feeling.NoGrip)]
    public void In_slow_corners_bars_and_springs_come_first_and_in_fast_ones_wing_and_heights(Feeling complaint)
    {
        var all = Ideas(null);
        foreach (var speed in new[] { CornerSpeed.Slow, CornerSpeed.Fast })
        {
            var ideas = Ideas(speed);
            Assert.Equal(speed == CornerSpeed.Fast, IsAir(ideas[0]));
            Assert.Equal(speed == CornerSpeed.Slow, IsAir(ideas[^1]));
            // The same things in another order, and among their like as before.
            Assert.Equal([.. all.Where(IsAir), .. all.Where(id => !IsAir(id))], (string[])[.. ideas.Where(IsAir), .. ideas.Where(id => !IsAir(id))]);
        }
        Assert.Equal(all, Ideas(CornerSpeed.Medium));

        string[] Ideas(CornerSpeed? speed) => [.. Recipes.Propose(Gt3(), Facts, complaint, FeelingPhase.Middle, speed: speed).Select(idea => idea.SettingId)];
        static bool IsAir(string id) => id.EndsWith("-wing", StringComparison.Ordinal) || id.EndsWith("ride-height", StringComparison.Ordinal);
    }

    /// <summary>The bias is what he can turn himself, at once, and back again.</summary>
    [Theory]
    [InlineData(FeelingPhase.Braking, true)]
    [InlineData(FeelingPhase.Entry, true)]
    [InlineData(FeelingPhase.Middle, false)]
    [InlineData(FeelingPhase.Exit, false)]
    public void While_he_brakes_the_bias_comes_first(FeelingPhase phase, bool isFirst)
    {
        Assert.Equal(isFirst, Recipes.Propose(Gt3(), Facts, Feeling.Oversteer, phase)[0].SettingId == "brake-bias");
        Assert.Equal(isFirst, Recipes.Propose(Gt3(), Facts, Feeling.Understeer, phase, speed: CornerSpeed.Fast)[0].SettingId == "brake-bias");
    }

    /// <summary>On the straight the air sucks the car down and lets go of it again: height and stiffness. On bumps the same made it worse.</summary>
    [Fact]
    public void Against_bouncing_the_springs_get_stiffer_on_the_straight_and_softer_on_bumps()
    {
        Assert.Equal((-1, 1), (Recipes.Helps("front-heave-spring", Feeling.Bouncy, FeelingPhase.Everywhere), Recipes.Helps("front-heave-spring", Feeling.Bouncy, FeelingPhase.Straight)));
        Assert.Equal((0, 1), (Recipes.Helps("rear-ride-height", Feeling.Bouncy, FeelingPhase.Everywhere), Recipes.Helps("rear-ride-height", Feeling.Bouncy, FeelingPhase.Straight)));
    }

    [Fact]
    public void With_front_wheel_drive_traction_comes_from_a_softer_front_and_a_stiffer_rear()
    {
        foreach (var (kind, front, rear) in new[] { ("GT3", 0, -1), ("TCR", -1, 1) })
        {
            var ideas = Recipes.Propose(Gt3(), Facts with { Class = kind }, Feeling.NoTraction, FeelingPhase.Exit);
            Assert.Equal((front, rear), (More("front-bar"), More("rear-bar")));

            // More of it, whichever way the numbers of this car count.
            int More(string id) => (ideas.FirstOrDefault(idea => idea.SettingId == id)?.Up ?? 0) * Recipes.WayOf(Gt3(), id, Facts);
        }
    }

    // ---- the page ----

    [Theory]
    [InlineData(1180, 820, 1)]
    [InlineData(860, 560, 1)]
    [InlineData(860, 560, 1.5f)]
    public void He_writes_a_word_on_the_page_sees_what_it_means_and_removes_it_with_a_click(int width, int height, float scale)
    {
        const string line = "sleepy: it has no grip, front and rear, on exit";
        var evening = new SetupEvening(Gt3());
        evening.Drive(8);
        var window = new SetupWindow(evening, width, height, scale).Click("Results").ScrollTo("Add a word").Click("Add a word").ScrollTo("Your word").Click("sleepy").Type("Sleepy");
        window.ScrollTo("Everywhere").Click("Everywhere").Click("On exit").ScrollTo("Add");
        for (var i = 0; i < 4; i++) window.ScrollDown();
        window.Click("Add");
        Assert.Equal([new OwnWord("sleepy", Feeling.NoGrip, FeelingPhase.Exit, 0)], evening.Lab.Words);
        window.ScrollUp().ScrollTo(line);
        Assert.Empty(window.CutOff().Concat(window.OnTopOfEachOther()));
        window.Press($"Remove {line}");
        Assert.Empty(evening.Lab.Words);
        Assert.DoesNotContain(line, window.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_an_engineer_and_without_words_the_page_says_nothing_of_them()
    {
        var evening = new SetupEvening(Gt3());
        var window = new SetupWindow(evening);
        window.Settings.Engineer.On = false;
        Assert.DoesNotContain("Your words", window.Click("Results").Text, StringComparison.Ordinal);
        evening.Lab.LearnWord("sleepy", Feeling.NoGrip, FeelingPhase.Everywhere);
        Assert.Contains("sleepy: it has no grip, front and rear", window.Wait().Text, StringComparison.Ordinal);
    }
}
