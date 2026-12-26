using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>A lap is a conversation: what he says after the line, right before the place and behind it to a driver with one fault, and what when the fault is gone.</summary>
public sealed class TipTalkTests
{
    private static readonly TargetTurn[] Limit = TargetStage.AtTheLimit();

    /// <summary>From lap to lap, see <see cref="TargetStage.Human"/>. Whoever brakes later than the car can is quicker here than any car.</summary>
    private const float Spread = 0.1f;

    /// <summary>He has clean laps of his own to be measured against before he picks up the fault.</summary>
    private static Evening Practice(TalkLevel level = TalkLevel.Normal, SessionKind kind = SessionKind.Practice) =>
        new Evening(null, settings => settings.Engineer.TalkLevel = level, kind).Drive(Limit, 4, Spread);

    private static TargetTurn[] With(string fault, int turn) => fault switch
    {
        "brakes early" => TargetStage.BrakesEarlierAsHard(Limit, turn, 20), "slow inside" => TargetStage.SlowerInside(Limit, turn), "late on the throttle" => TargetStage.ThrottleLater(Limit, turn, 40), _ => TargetStage.LiftsEarlier(Limit, turn, 90),
    };

    private static float LapTime => TargetStage.Lap(Limit).Time;

    // ---- one fault in one corner ----

    /// <summary>The proof that is wanted: the right corner with the right reason, a reminder right before it, and when the fault is gone he says that it is better and leaves it.</summary>
    [Theory]
    [InlineData("brakes early", 3, "brakes_early", "brake_later")]
    [InlineData("slow inside", 6, "slow_inside", "more_speed")]
    [InlineData("late on the throttle", 0, "rolls", "throttle_earlier")]
    [InlineData("lifts", 8, "lifts", "keep_down")]
    public void One_fault_is_named_where_it_is_with_its_reason_and_is_over_when_it_is_gone(string fault, int turn, string does, string shall)
    {
        var evening = Practice();
        var (driver, brakes, brakesAt) = (With(fault, turn), 0f, new List<(double At, float Metres)>());
        evening.Then = () =>
        {
            var frame = evening.Race.Frame;
            if (frame.Player.Brake > 0.05f && brakes <= 0.05f) brakesAt.Add((evening.Race.Now, frame.PlayerCar.LapFraction * TargetStage.Length));
            brakes = frame.Player.Brake;
        };
        evening.Drive(driver, 4, Spread);
        var told = evening.Coached.ToList();
        Assert.True(told.Count >= 3, Story(evening));
        Assert.All(told, tip => Assert.Equal(turn + 1, tip.Turn));
        Assert.All(told, tip => Assert.True((tip.Does.Length == 0 || tip.Does.StartsWith(does, StringComparison.Ordinal)) && (tip.Shall.Length == 0 || tip.Shall.StartsWith(shall, StringComparison.Ordinal)), $"{tip.Does} {tip.Shall} {Story(evening)}"));
        Assert.Contains(told, tip => tip.Does.Length > 0);
        // Shortly before the place, and over before he brakes there.
        var reminders = told.Where(tip => tip.Call.Name == "tip.now").ToList();
        Assert.NotEmpty(reminders);
        Assert.All(reminders, tip =>
        {
            var (at, metres) = brakesAt.First(braking => braking.At > tip.From);
            Assert.Equal(driver[turn].Brakes, metres, 30f);
            Assert.InRange(at - tip.Until, 0.5, 6);
        });
        Assert.All(reminders.Zip(reminders.Skip(1)), two => Assert.True(two.Second.From - two.First.From > LapTime * 0.9f, Story(evening)));

        // He has got it. Behind the corner he hears it, and nothing more about it.
        var before = evening.Coached.Count();
        evening.Drive(Limit, 4, Spread);
        var after = evening.Coached.Skip(before).ToList();
        var better = after.First(tip => tip.Call.Name is "tip.better" or "lap.better");
        // Measured until he is out of the corner. What a good exit brings on the whole straight comes on top of it.
        var truth = TargetStage.Lap(driver).Time - LapTime;
        Assert.InRange(better.Of("tip.gained_s"), truth * 0.6f, truth + 0.1f);
        Assert.DoesNotContain(after.SkipWhile(tip => tip != better).Skip(1), tip => tip.Turn == turn + 1);
    }

    [Fact]
    public void Three_tries_and_then_he_leaves_it_for_a_while()
    {
        var evening = Practice();
        var began = evening.Race.Now;
        evening.Drive(With("slow inside", 6), 13, Spread);
        int[] laps = [.. evening.Coached.Select(tip => (int)((tip.From - began) / LapTime)).Distinct()];
        // He hears of it, tries it on three laps in a row, hears nothing of this corner for six, and once more.
        Assert.True(laps.Length >= 5 && laps.Take(4).SequenceEqual([laps[0], laps[0] + 1, laps[0] + 2, laps[0] + 3]) && laps[4] - laps[3] >= 6, $"{string.Join(" ", laps)}\n{Story(evening)}");
        // The time of the lap he hears all the same.
        Assert.True(evening.Said("lap.time").Count() >= 6, Story(evening));
    }

    [Fact]
    public void Another_corner_that_costs_clearly_more_comes_first()
    {
        var (evening, driver) = (Practice(), TargetStage.BrakesEarlierAsHard(Limit, 3, 10));
        evening.Drive(driver, 3, Spread);
        Assert.All(evening.Coached, tip => Assert.Equal(4, tip.Turn));
        Assert.NotEmpty(evening.Coached);
        driver[6] = TargetStage.SlowerInside(Limit, 6, 5)[6];
        evening.Drive(driver, 3, Spread);
        Assert.True(evening.Coached.Last(tip => tip.Call.Name == "lap.tip").Turn == 7, Story(evening));
    }

    /// <summary>Never more at once than a driver dares, and less when he has never done it himself: then somebody else's lap is the measure.</summary>
    [Theory]
    [InlineData(false, 15)]
    [InlineData(true, 10)]
    public void He_asks_for_a_few_metres_at_a_time(bool isAnothers, int most)
    {
        var evening = isAnothers ? new Evening(TargetStage.Lap(Limit), settings => settings.Engineer.TalkLevel = TalkLevel.Normal) : Practice();
        evening.Drive(TargetStage.BrakesEarlier(Limit, 3, 45), isAnothers ? 6 : 3, Spread);
        var metres = evening.Coached.Select(tip => tip.Of("tip.brake_later_m")).Where(value => value > 0).ToList();
        Assert.True(metres.Count > 0 && metres.TrueForAll(value => value <= most), $"{string.Join(" ", metres)}\n{Story(evening)}");
    }

    /// <summary>What it has cost him is told once. That is no habit, and nothing to remind him of.</summary>
    [Fact]
    public void Whoever_runs_wide_hears_where_and_what_it_was_worth()
    {
        var evening = Practice();
        evening.Game = frame => { if (frame.PlayerCar.LapFraction * TargetStage.Length is > 3560 and < 3620) frame.Cars[0].Spot = TrackSpot.OffTrack; };
        evening.Drive(With("slow inside", 6), 1, Spread);
        evening.Game = _ => { };
        evening.Drive(Limit, 2, Spread);
        var tip = Assert.Single(evening.Coached);
        Assert.Equal((7, "lap.tip"), (tip.Turn, tip.Call.Name));
        Assert.Matches("(?i)wide", tip.Text);
        Assert.Equal(TargetStage.Lap(With("slow inside", 6)).Time - LapTime, tip.Of("tip.lost_s"), 0.12f);
    }

    /// <summary>He was to brake a little later, and it was far too late.</summary>
    [Fact]
    public void Whoever_overdoes_it_hears_that_it_was_too_much()
    {
        var evening = Practice().Drive(With("brakes early", 3), 3, Spread);
        Assert.Empty(evening.Said("tip.deep"));
        var driver = (TargetTurn[])Limit.Clone();
        driver[3] = driver[3] with { Brakes = driver[3].Brakes + 18 };
        evening.Drive(driver, 1, Spread);
        Assert.True(evening.Said("tip.deep").Any() && !evening.Said("tip.better").Any(), Story(evening));
    }

    /// <summary>On cold tyres and under a yellow flag nobody is told to brake later.</summary>
    [Fact]
    public void Under_a_yellow_flag_he_reminds_of_nothing()
    {
        var evening = Practice();
        evening.Drive(With("brakes early", 3), 1, Spread);
        evening.Game = frame => frame.Flags |= TrackFlags.Yellow;
        evening.Drive(With("brakes early", 3), 3, Spread);
        Assert.Empty(evening.Said("tip.now"));
        Assert.Empty(evening.Said("tip.same"));
        evening.Game = _ => { };
        evening.Drive(With("brakes early", 3), 2, Spread);
        Assert.True(evening.Said("tip.now").Any(), Story(evening));
    }

    /// <summary>On a short straight he lifts before the middle of it: that is this corner all the same, and not the one before.</summary>
    [Fact]
    public void A_lift_on_a_short_straight_belongs_to_the_corner_that_comes()
    {
        var evening = Practice().Drive(With("lifts", 2), 4, Spread);
        Assert.NotEmpty(evening.Coached);
        Assert.All(evening.Coached, tip => Assert.Equal(3, tip.Turn));
        Assert.Contains(evening.Coached, tip => tip.Does.StartsWith("lifts", StringComparison.Ordinal));
    }

    /// <summary>In real telemetry he lost a second in the last corner, was told so, and found three tenths of it on the next lap. "Same again", he heard, because he was no quicker there than he usually is.</summary>
    [Fact]
    public void Better_is_what_is_better_than_the_pass_that_he_was_told_of()
    {
        var evening = Practice();
        evening.Drive(TargetStage.SlowerInside(Limit, 6, 8 / 3.6f), 3, Spread).Drive(TargetStage.SlowerInside(Limit, 6, 13 / 3.6f), 1, Spread);
        var before = evening.Line.Heard.Count;
        evening.Drive(TargetStage.SlowerInside(Limit, 6, 8 / 3.6f), 1, Spread);
        var verdict = Assert.Single(evening.Line.Heard[before..], heard => heard.Call.Name is "tip.better" or "tip.same");
        Assert.True(verdict.Call.Name == "tip.better", Story(evening));
        var found = TargetStage.Lap(TargetStage.SlowerInside(Limit, 6, 13 / 3.6f)).Time - TargetStage.Lap(TargetStage.SlowerInside(Limit, 6, 8 / 3.6f)).Time;
        var gained = verdict.Call.Facts.Facts.First(fact => fact.Path == "tip.gained_s").Value;
        Assert.InRange(gained, found - 0.1f, found + 0.1f);
        // And that there is more in it he hears too.
        Assert.Contains(verdict.Call.Facts.Facts, fact => fact.Path == "tip.left_s");
    }

    /// <summary>Turn five lies right behind turn four: in front of it nobody can say anything. So he hears it one corner earlier, and that this is not the one.</summary>
    [Fact]
    public void Where_there_is_no_calm_before_a_corner_he_hears_it_one_corner_earlier()
    {
        var evening = Practice();
        var (brakes, brakesAt) = (0f, new List<(double At, float Metres)>());
        evening.Then = () =>
        {
            var frame = evening.Race.Frame;
            if (frame.Player.Brake > 0.05f && brakes <= 0.05f) brakesAt.Add((evening.Race.Now, frame.PlayerCar.LapFraction * TargetStage.Length));
            brakes = frame.Player.Brake;
        };
        evening.Drive(With("slow inside", 4), 4, Spread);
        var reminders = evening.Coached.Where(tip => tip.Call.Name == "tip.now").ToList();
        Assert.NotEmpty(reminders);
        Assert.All(reminders, tip =>
        {
            Assert.Equal(5, tip.Turn);
            Assert.Matches("(?i)after this|one more|next but one", tip.Text);
            // And over before he brakes for the corner that comes first.
            var (at, metres) = brakesAt.First(braking => braking.At > tip.From);
            Assert.InRange(metres, 1850, 2080);
            Assert.InRange(at - tip.Until, 0.5, 8);
        });
    }

    /// <summary>In a mod, and where the game counts otherwise than the circuit, a corner has no number. On two of three real circuits he never spoke of the one that cost most.</summary>
    [Fact]
    public void A_corner_without_a_name_is_the_next_one_right_before_it()
    {
        var evening = new Evening(null, settings => settings.Engineer.TalkLevel = TalkLevel.Normal, hasNumbers: false).Drive(Limit, 4, Spread).Drive(With("slow inside", 6), 4, Spread);
        var reminders = evening.Said("tip.now").ToList();
        Assert.NotEmpty(reminders);
        Assert.All(reminders, reminder =>
        {
            Assert.Matches("(?i)next (corner|one)", reminder.Text);
            Assert.InRange(evening.Race.Track.Corners[6].BrakingStart * TargetStage.Length, 3300, 3560);
        });
        // The time of the lap he hears, and no "at sixty-eight percent of the lap".
        Assert.DoesNotContain(evening.Line.Heard, heard => heard.Text.Contains("percent", StringComparison.Ordinal));
        Assert.NotEmpty(evening.Said("lap.time"));
        var before = evening.Line.Heard.Count;
        evening.Drive(Limit, 2, Spread);
        Assert.Contains(evening.Line.Heard[before..], heard => heard.Call.Name == "tip.better");
    }

    /// <summary>Recorded with two readings a second, two of eleven corners were known. "You're slow in the last corner", he said, and it was somewhere on the half of the lap before it.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    public void Where_only_some_of_the_corners_are_known_he_speaks_of_none(int turn)
    {
        var evening = new Evening(null, settings => settings.Engineer.TalkLevel = TalkLevel.Normal, hasNumbers: false, turns: 18).Drive(Limit, 4, Spread).Drive(With("slow inside", turn), 4, Spread);
        Assert.DoesNotContain(evening.Line.Heard, heard => heard.Call.Name.StartsWith("tip.", StringComparison.Ordinal) || heard.Text.Contains("corner", StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(evening.Said("lap.time"));
    }

    [Theory]
    [InlineData(8, "last corner")]
    [InlineData(0, "first corner")]
    public void The_first_and_the_last_corner_everybody_knows(int turn, string name)
    {
        var evening = new Evening(null, settings => settings.Engineer.TalkLevel = TalkLevel.Normal, hasNumbers: false).Drive(Limit, 4, Spread).Drive(With("slow inside", turn), 3, Spread);
        Assert.Contains(evening.Coached, tip => tip.Call.Name == "lap.tip" && tip.Text.Contains(name, StringComparison.OrdinalIgnoreCase));
        Assert.All(evening.Coached, tip => Assert.Contains(name, tip.Call.Facts.Facts.First(fact => fact.Path == "tip.corner").Text, StringComparison.Ordinal));
    }

    /// <summary>He is through the next corner already when there is time to say how this one went: then "same again" could be that one.</summary>
    [Theory]
    [InlineData("no", "Same again. Let it roll.")]
    [InlineData("yes", "Turn five, same again. Let it roll.")]
    public void Behind_another_corner_he_says_which_one_he_means(string passed, string words)
    {
        var sheet = new FactSheet(new Units(true, true), sendNames: false).Block("tip").Where("corner", new Place(PlaceKind.Turn, 5, "", 0.4f)).Where("where", new Place(PlaceKind.Turn, 5, "", 0.4f)).Word("again", "yes").Word("do", "more_speed_2").Word("briefly", "more_speed_2").Word("passed", passed);
        Assert.Equal(words, new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English)).Say("tip.same", sheet)!.Text);
    }

    // ---- where nobody shall be told anything ----

    /// <summary>The first corner comes right behind the line: how it went there he hears before the time of the lap, and what to do there he hears in time and not when he is through.</summary>
    [Fact]
    public void A_corner_right_behind_the_line_is_talked_about_like_every_other()
    {
        var evening = new Evening(null, settings => settings.Engineer.TalkLevel = TalkLevel.Normal) { Game = new OtherLine(300).Move };
        evening.Drive(Limit, 5, Spread).Drive(With("brakes early", 0), 4, Spread);
        Assert.All(evening.Coached, tip => Assert.Equal(1, tip.Turn));
        Assert.Contains(evening.Coached, tip => tip.Call.Name == "tip.now");
        var before = evening.Line.Heard.Count;
        evening.Drive(Limit, 2, Spread);
        var after = evening.Line.Heard[before..].ToList();
        var better = after.FindIndex(heard => heard.Call.Name is "tip.better" or "lap.better");
        Assert.True(better >= 0, Story(evening));
        // Once he has got it right nobody asks him for it any more.
        Assert.DoesNotContain(evening.Coached.SkipWhile(tip => tip.Call.Name is not ("tip.better" or "lap.better")).Skip(1), tip => tip.Turn == 1);
    }

    /// <summary>He has found it before anybody could speak of it.</summary>
    [Fact]
    public void Whoever_gets_it_right_at_once_is_not_told_what_he_did_wrong_before()
    {
        var evening = new Evening(null, settings => settings.Engineer.TalkLevel = TalkLevel.Normal) { Game = new OtherLine(300).Move };
        evening.Drive(Limit, 5, Spread).Drive(With("brakes early", 0), 1, Spread).Drive(Limit, 3, Spread);
        Assert.DoesNotContain(evening.Coached, tip => tip.Turn == 1 && tip.Call.Name is not "lap.better");
    }

    /// <summary>Whoever is careful under a yellow flag has lost nothing that he could find.</summary>
    [Fact]
    public void What_a_yellow_flag_has_cost_is_not_his_fault()
    {
        var evening = Practice();
        evening.Game = frame => { if (frame.PlayerCar.LapFraction * TargetStage.Length is > 3300 and < 3700) frame.Flags |= TrackFlags.Yellow; };
        evening.Drive(With("slow inside", 6), 3, Spread);
        Assert.Empty(evening.Coached);
    }

    /// <summary>It gets wetter: everybody is slower, and nobody shall carry more speed.</summary>
    [Fact]
    public void On_a_road_that_gets_wetter_nobody_is_asked_for_more()
    {
        var evening = Practice();
        evening.Model = () => Planted.Set(evening.Race.Weather, nameof(WeatherTrend.Track), TrackTrend.GettingWetter);
        evening.Drive(With("slow inside", 6), 4, Spread);
        Assert.Empty(evening.Coached);
        Assert.NotEmpty(evening.Said("lap.time"));
    }

    /// <summary>One corner among many: it does not explain the lap, and he would drive the next one for nothing.</summary>
    [Fact]
    public void A_lap_that_was_slow_everywhere_is_not_blamed_on_one_corner()
    {
        var driver = Limit;
        for (var turn = 0; turn < Limit.Length; turn++) driver = TargetStage.BrakesEarlier(driver, turn, 25);
        var evening = Practice().Drive(TargetStage.SlowerInside(driver, 6, 2.5f), 1, Spread).Drive(Limit, 1, Spread);
        Assert.DoesNotContain(evening.Coached, tip => tip.IsSlip);
    }

    // ---- what he remembers ----

    /// <summary>What he tells is what this lap has lost there: that the driver sees on his delta too.</summary>
    [Fact]
    public void The_loss_he_tells_is_that_of_this_lap()
    {
        var (evening, much) = (Practice(), TargetStage.SlowerInside(Limit, 6, 5));
        evening.Drive(With("slow inside", 6), 1, Spread).Drive(much, 1, Spread);
        evening.Drive(Limit, 1, Spread);
        var last = evening.Coached.Last(tip => tip.Call.Name == "lap.tip" && !float.IsNaN(tip.Of("tip.lost_s")));
        Assert.Equal(TargetStage.Lap(much).Time - LapTime, last.Of("tip.lost_s"), 0.15f);
    }

    /// <summary>He has given up on it after three tries, and two laps later it works.</summary>
    [Fact]
    public void What_works_later_is_not_forgotten()
    {
        var evening = Practice().Drive(With("slow inside", 6), 7, Spread);
        var before = evening.Coached.Count();
        evening.Drive(Limit, 3, Spread);
        var better = Assert.Single(evening.Coached.Skip(before));
        Assert.Equal((7, "lap.better"), (better.Turn, better.Call.Name));
        Assert.InRange(better.Of("tip.gained_s"), 0.15f, 0.5f);
    }

    /// <summary>Three laps alike are no rhythm as long as one corner costs him on every one of them.</summary>
    [Fact]
    public void Praise_does_not_hide_a_tip()
    {
        var evening = new Evening(null, settings => settings.Engineer.TalkLevel = TalkLevel.Normal).Drive(Limit, 2, 0).Drive(With("slow inside", 6), 6, 0);
        Assert.NotEmpty(evening.Coached);
        Assert.Empty(evening.Said("praise.rhythm"));
    }

    /// <summary>In a race every lap counts, whatever the game thinks of its time.</summary>
    [Fact]
    public void Only_in_practice_a_lap_can_count_for_nothing()
    {
        foreach (var kind in new[] { SessionKind.Practice, SessionKind.Race })
        {
            var evening = Practice(kind: kind);
            evening.Game = frame => frame.Player.LapInvalid = true;
            evening.Drive(Limit, 3, Spread);
            Assert.Equal(kind == SessionKind.Practice, evening.Line.Heard.Any(heard => heard.Call.Facts.Facts.Any(fact => fact.Path == "lap.counts")));
        }
    }

    // ---- how much ----

    [Fact]
    public void Whoever_wants_little_hears_one_line_after_his_best_laps()
    {
        var evening = Practice(TalkLevel.Quiet).Drive(With("slow inside", 6), 5, Spread).Drive(Limit, 3, spread: 0);
        Assert.Empty(evening.Coached);
        Assert.All(evening.Line.Heard, heard => Assert.True(heard.Call.Name == "lap.time" && heard.Call.Facts.Facts.Any(fact => fact.Path is "lap.best" or "lap.first"), heard.Text));
        Assert.InRange(evening.Line.Heard.Count, 2, 6);
    }

    /// <summary>"Not this again" after the time of a lap is about times. Where he loses them he still hears.</summary>
    [Fact]
    public void Whoever_wants_no_lap_times_still_hears_where_he_loses()
    {
        var evening = Practice();
        evening.Settings.Engineer.SilentKinds.Add("praise");
        while (evening.Line.Heard is not [.., { Call.Name: "lap.time" }]) evening.Drive(Limit, 1, Spread);
        Assert.True(evening.Director.Handle(Hearing.Understand("Not this again", Language.English), evening.Race));
        var before = evening.Said("lap.time").Count();
        evening.Drive(With("slow inside", 6), 4, Spread);
        Assert.Equal(before, evening.Said("lap.time").Count());
        Assert.True(evening.Said("lap.tip").Count() >= 2, Story(evening));
        Assert.All(evening.Said("lap.tip"), heard => Assert.DoesNotContain(heard.Call.Facts.Facts, fact => fact.Path == "lap.time"));
    }

    /// <summary>A place every third lap, right before it once more, and praise when it has worked: "same again" is for practice.</summary>
    [Fact]
    public void In_a_race_he_teaches_on_every_third_lap()
    {
        var evening = Practice(kind: SessionKind.Race);
        var began = evening.Race.Now;
        var driver = With("slow inside", 6);
        driver[8] = TargetStage.SlowerInside(Limit, 8, 1.5f)[8];
        evening.Drive(driver, 9, Spread);
        var laps = evening.Said("lap.tip").Select(heard => (int)((heard.From - began) / LapTime)).ToList();
        Assert.True(laps.Count >= 2 && laps.Zip(laps.Skip(1)).All(two => two.Second - two.First >= 3), $"{string.Join(" ", laps)}\n{Story(evening)}");
        Assert.NotEmpty(evening.Said("tip.now"));
        Assert.Empty(evening.Said("tip.same"));
        Assert.All(evening.Coached, tip => Assert.True(tip.Turn is 7 or 9 && (tip.Does.Length == 0 || tip.Does.StartsWith("slow_inside", StringComparison.Ordinal)), tip.Text));
        // After a lap without a word he hears at least the time of it.
        Assert.All(evening.Line.Heard.Zip(evening.Line.Heard.Skip(1)), two => Assert.True(two.Second.From - two.First.Until < LapTime * 2.2f, Story(evening)));
    }

    /// <summary>In a race he has another tank than whoever drove one quick lap for others: that lap is for practice.</summary>
    [Fact]
    public void In_a_race_only_his_own_laps_are_the_measure()
    {
        var evening = new Evening(TargetStage.Lap(Limit), settings => settings.Engineer.TalkLevel = TalkLevel.Normal, SessionKind.Race).Drive(With("slow inside", 6), 9, Spread);
        Assert.Empty(evening.Coached);
    }

    /// <summary>On a qualifying lap nobody talks. When it is over he hears where the last one has lost most.</summary>
    [Fact]
    public void In_qualifying_he_waits_until_the_fast_laps_are_over()
    {
        var evening = Practice(kind: SessionKind.Qualifying).Drive(With("slow inside", 6), 3, Spread);
        Assert.Empty(evening.Line.Heard);
        evening.Game = frame => frame.Player.Driving = false;
        evening.Drive(Limit, 1);
        var tip = Assert.Single(evening.Coached);
        Assert.Equal((7, "tip.what"), (tip.Turn, tip.Call.Name));
    }

    // ---- the words for a lap ----

    [Theory]
    [InlineData(103.94f, float.NaN, true, false, "forty-three nine", "")]
    [InlineData(103.94f, 0.6f, true, false, "forty-three nine", "six tenths")]
    [InlineData(103.94f, -0.31f, true, false, "forty-three nine", "three tenths|best")]
    [InlineData(103.94f, -0.01f, true, false, "forty-three nine", "touch|just|hair")]
    [InlineData(103.94f, 0.02f, true, false, "forty-three nine", "same as|right on|level with")]
    [InlineData(103.94f, -0.2f, true, true, "forty-three nine", "class")]
    [InlineData(103.94f, float.NaN, false, false, "forty-three nine", "count|valid")]
    [InlineData(103.94f, -8.9f, true, false, "forty-three nine", "best")]
    // How far off he is he has heard on the lap before. "Still" is said of what sounds the same, not of what is nearly the same.
    [InlineData(103.94f, 0.6f, true, false, "forty-three nine", "again|another|still|same (time|as the last)", 0.02f)]
    [InlineData(103.94f, 0.6f, true, false, "", "off|down|slower", -0.03f)]
    public void What_a_lap_was_is_said_as_racers_say_it(float time, float off, bool counts, bool ofClass, string spoken, string against, float since = float.NaN)
    {
        var sheet = RacePicture.For("lap.time", new RaceState(Wsr.Core.Knowledge.NoKnowledge.Instance), new PictureRules(new Units(true, true), true, false), new CallSubject(-1, Lap: new LapTalk { Time = time, Off = off, Since = since, Counts = counts, OfClass = ofClass }));
        var phrases = new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English));
        for (var i = 0; i < 4; i++)
        {
            var text = phrases.Say("lap.time", sheet)!.Text;
            Assert.Contains(spoken, text, StringComparison.OrdinalIgnoreCase);
            Assert.Matches($"(?i){against}", text);
            // "Best by eight point nine" is what everybody does on his second lap, and "just" it is not.
            if (off < -2) Assert.DoesNotMatch("(?i)eight|just|touch|hair", text);
            // The first time he does not know the minute yet, also when there is no room for more.
            if (float.IsNaN(off) && counts) Assert.All([text, phrases.Say("lap.time", sheet, room: 2)!.Text], words => Assert.Contains("one forty-three", words, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static string Story(Evening evening) => string.Join("\n", evening.Director.Calls.All.Select(remark => $"{remark.Clock:0.0} lap {remark.Lap} {remark.Call} {remark.Fate} {remark.Why} \"{remark.Text}\""));
}
