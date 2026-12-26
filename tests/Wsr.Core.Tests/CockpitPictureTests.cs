using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>How the Now panel and its small neighbours are drawn, in every state they have.</summary>
public sealed class CockpitPictureTests
{
    private static readonly OverlaySettings Everything = new() { Options = { ["lap"] = "on", ["last-race"] = "on" } };

    internal static IEnumerable<(string Title, Overlay Overlay, CockpitStage Stage, OverlaySettings? Settings)> All() =>
        CockpitStage.Moments().Select(moment => (moment.Title, (Overlay)new NowOverlay(), moment.Stage, (OverlaySettings?)null)).Concat(CockpitStage.Signs());

    [Fact]
    public void No_word_and_no_number_is_cut_off_in_any_size()
    {
        foreach (var (title, overlay, stage, settings) in All())
            foreach (var size in (float[])[11, 13, 15, 18.5f, 22.5f, 30])
                Assert.True(CockpitStage.CutOff(stage.Draw(overlay, size, settings)) is [], $"{title} at {size}: {string.Join(", ", CockpitStage.CutOff(stage.Draw(overlay, size, settings)))}");
    }

    /// <summary>Everything that a tap can mean beside everything that can stand there.</summary>
    [Fact]
    public void The_sign_for_the_tap_never_costs_a_word()
    {
        foreach (var (title, stage) in CockpitStage.Moments())
            foreach (var tap in (string[])["", "stop", "not this again", "confirm", "copy", "what was that", "what did I miss", "say again"])
                foreach (var size in (float[])[11, 15, 22.5f])
                {
                    stage.Context.Tap = tap;
                    var list = stage.Draw(new NowOverlay(), size);
                    Assert.True(CockpitStage.CutOff(list) is [], $"{title}, {tap} at {size}: {string.Join(", ", CockpitStage.CutOff(list))}");
                    Assert.True(CockpitStage.Covered(list) is [], $"{title}, {tap} at {size}");
                }
    }

    [Fact]
    public void The_narrow_panel_still_says_everything_in_its_top_line()
    {
        var (narrow, missing) = (new OverlaySettings { Wide = 0.7f }, new List<string>());
        foreach (var (title, stage) in CockpitStage.Moments())
        {
            var list = stage.Draw(new NowOverlay(), 15, narrow);
            foreach (var cut in CockpitStage.CutOff(list))
                if (list.Commands.ToArray().Any(command => command.Kind == DrawKind.Text && command.Box.Bottom < list.Height / 2 && list.TextOf(command).SequenceEqual(cut)))
                    missing.Add($"{title}: {cut}");
        }
        Assert.Equal([], missing);
    }

    /// <summary>"BO... NRG 88%": he had pulled the panel narrow and high, the sign had grown with the line, and nothing was left for the one thing he has to do.</summary>
    [Fact]
    public void However_narrow_and_high_he_pulls_the_panel_the_order_is_read_to_its_end_and_as_large_as_its_number()
    {
        var missing = new List<string>();
        foreach (var (title, stage) in CockpitStage.Moments())
            foreach (var size in (float[])[11, 14.11f, 22.5f])
                foreach (var (wide, high) in ((float, float)[])[(0.7f, 1.4f), (0.7f, 2.6f), (1, 2), (1.5f, 4)])
                {
                    var list = stage.Draw(new NowOverlay(), size, new OverlaySettings { Wide = wide, High = high });
                    // A long sentence below it may end with dots, as in every panel that is too small for it.
                    var top = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text && command.Box.Bottom < list.Height / 2).ToArray();
                    missing.AddRange(top.Where(command => CockpitStage.CutOff(list).Contains(list.TextOf(command).ToString())).Select(command => $"{title} at {size}, {wide} x {high}: {list.TextOf(command)}"));
                    missing.AddRange(CockpitStage.Covered(list).Select(text => $"{title} at {size}, {wide} x {high}: something lies on {text}"));
                    if (top.FirstOrDefault(command => list.TextOf(command).SequenceEqual("BOX THIS LAP")) is { Length: > 0 } order)
                        Assert.All(top, other => Assert.Equal(order.Resource, other.Resource));
                }
        Assert.Equal([], missing);
    }

    /// <summary>In a higher panel the letters are larger, and what the engineer had said lost its end there. And the two halves of his sentence stood as far apart as two different things.</summary>
    [Fact]
    public void However_high_he_pulls_the_panel_a_sentence_stays_whole_and_together()
    {
        var (overlay, look, sentences) = (new NowOverlay(), new LookSettings(), 0);
        foreach (var (title, stage) in CockpitStage.Moments())
            foreach (var (wide, high) in ((float, float)[])[(1, 1.5f), (1, 2), (1, 3), (1.2f, 1.5f), (1.6f, 4)])
            {
                var start = new Sizing(overlay, stage.Context, new OverlaySettings { TextSize = overlay.Spec.HundredPercent }, look, CockpitStage.Fonts, 14.11f);
                var wider = new Sizing(overlay, stage.Context, start.To((int)(start.Now.Width * wide), start.Now.Height, Edges.Right, out _), look, CockpitStage.Fonts, 14.11f);
                var settings = wider.To(wider.Now.Width, (int)(start.Now.Height * high), Edges.Bottom, out _);
                var (list, style) = (stage.Draw(overlay, 14.11f, settings), CockpitStage.Dress(overlay, stage.Info, 14.11f, settings));
                Assert.True(CockpitStage.CutOff(list) is [], $"{title}, {wide} x {high}: {string.Join(", ", CockpitStage.CutOff(list))}");
                sentences += Together(list, style);
            }
        Assert.True(sentences > 5, $"{sentences}");
    }

    /// <summary>Since he thinks for himself he says two sentences where he used to say one. Their end was cut off at the start size, and whoever pulled the panel higher to read more read less of it.</summary>
    [Fact]
    public void A_long_answer_can_be_read_to_its_end()
    {
        const string answer = "The rear is loose in fast corners because the wing is low for this track. Two clicks more wing cost about 3 km/h on the straight and give you the confidence back in turns three and ten.";
        var (overlay, look, start) = (new NowOverlay(), new LookSettings(), new OverlaySettings { TextSize = new NowOverlay().Spec.HundredPercent });
        foreach (var (title, stage) in CockpitStage.Moments().Take(4))
        {
            var letters = new List<int>();
            foreach (var (wide, high) in ((float, float)[])[(1, 1), (1, 1.5f), (1, 2), (1.2f, 2), (1.5f, 3)])
            {
                (stage.Context.Card, stage.Context.Tap) = (EngineerCard.Empty with { Text = answer, Speaker = "Engineer", Clock = stage.Context.Race.Now }, "say again");
                var first = new Sizing(overlay, stage.Context, start, look, CockpitStage.Fonts, 14.11f);
                var wider = new Sizing(overlay, stage.Context, first.To((int)(first.Now.Width * wide), first.Now.Height, Edges.Right, out _), look, CockpitStage.Fonts, 14.11f);
                var settings = wider.To(wider.Now.Width, (int)(first.Now.Height * high), Edges.Bottom, out _);
                var (list, style) = (stage.Draw(overlay, 14.11f, settings), CockpitStage.Dress(overlay, stage.Info, 14.11f, settings));
                Assert.True(CockpitStage.CutOff(list) is [] && CockpitStage.Covered(list) is [], $"{title}, {wide} x {high}: {string.Join(", ", CockpitStage.CutOff(list).Concat(CockpitStage.Covered(list)))}");
                Assert.Equal(1, Together(list, style));
                var rows = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text && answer.Contains(list.TextOf(command).ToString())).ToArray();
                Assert.Equal(answer, string.Join(' ', rows.Select(row => list.TextOf(row).ToString())));
                letters.Add(CockpitStage.Fonts.ById(rows[0].Resource).Size);
            }
            Assert.True(letters[2] > letters[0] && letters[4] > letters[2], $"{title}: {string.Join(", ", letters)}");
            // Where even the smallest letters are too many there are dots at the end, and nothing worse.
            foreach (var size in (float[])[0.4f, 0.5f, 0.65f, 0.8f])
                for (var length = 50; length <= answer.Length; length += 10)
                {
                    stage.Context.Card = stage.Context.Card with { Text = answer[..length] };
                    var list = stage.Draw(overlay, 14.11f, new OverlaySettings { TextSize = overlay.Spec.HundredPercent * size });
                    Assert.True(CockpitStage.Covered(list) is [] && CockpitStage.CutOff(list).Count <= (length > 130 ? 1 : 0), $"{title}, {length} letters at {size}");
                }
        }
    }

    /// <summary>The rows of what he says stand below each other, all the same way apart and no farther than the rows of other overlays. Gives back how many sentences have more than one.</summary>
    private static int Together(DisplayList list, OverlayStyle style)
    {
        var rows = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text && command.Box.X == 2 * style.Unit && list.TextOf(command).Length > 25).Select(command => CockpitStage.InkOf(list, command)).ToArray();
        for (var i = 1; i < rows.Length; i++)
        {
            Assert.Equal((rows[0].X, rows[1].Y - rows[0].Y), (rows[i].X, rows[i].Y - rows[i - 1].Y));
            Assert.InRange(rows[i].Y - rows[i - 1].Y, rows[i].Height, style.ValueHeight);
        }
        return rows.Length > 1 ? 1 : 0;
    }

    [Fact]
    public void Nothing_is_written_over_anything_else()
    {
        foreach (var (title, overlay, stage, settings) in All())
            foreach (var size in (float[])[11, 15, 22.5f, 30])
                NothingIn(stage.Draw(overlay, size, settings), $"{title} at {size}");
        foreach (var (title, stage) in CockpitStage.Moments())
            foreach (var wide in (float[])[0.7f, 1.5f])
                NothingIn(stage.Draw(new NowOverlay(), 15, new OverlaySettings { Wide = wide }), $"{title}, {wide} times as wide");

        static void NothingIn(DisplayList list, string title) => Assert.True(CockpitStage.Covered(list) is [], $"{title}: {string.Join(", ", CockpitStage.Covered(list))}");
    }

    [Fact]
    public void Everything_stays_inside_of_its_window()
    {
        foreach (var (title, overlay, stage, settings) in All())
        {
            var list = stage.Draw(overlay, 15, settings);
            var window = new Box(0, 0, list.Width, list.Height);
            foreach (var command in list.Commands.ToArray()) Assert.True(window.Union(CockpitStage.InkOf(list, command)) == window, $"{title}: {command.Kind} {command.Box}");
        }
    }

    /// <summary>Every repainted place costs smoothness. The seconds have the same room for one digit as for two, so nothing beside them moves.</summary>
    [Fact]
    public void When_the_seconds_run_down_only_they_change()
    {
        var stage = new CockpitStage();
        var (overlay, dirty) = (new NowOverlay(), new DirtyRegion());
        var topic = NowTopic.None with { Kind = NowKind.FasterBehind, Car = 0, Count = 2, Seconds = 10, Place = new Place(PlaceKind.Turn, 9, "", 0.6f), Value = 1 };
        var before = stage.Topic(topic).Draw(overlay);
        foreach (var seconds in (float[])[9, 8, 1, 0])
        {
            var after = stage.Topic(topic with { Seconds = seconds }).Draw(overlay);
            dirty.Compare(before, after);
            Assert.Equal(1, dirty.Count);
            Assert.InRange(dirty.Area, 1, before.Width * before.Height / 15);
            before = after;
        }
    }

    [Fact]
    public void The_same_moment_is_the_same_picture()
    {
        var dirty = new DirtyRegion();
        foreach (var (title, overlay, stage, settings) in All())
        {
            var style = CockpitStage.Dress(overlay, stage.Info, 15, settings);
            stage.Draw(overlay, style, new DisplayList());
            dirty.Compare(stage.Draw(overlay, style, new DisplayList()), stage.Draw(overlay, style, new DisplayList()));
            Assert.True(dirty.IsEmpty, title);
        }
    }

    [Fact]
    public void Only_lines_with_something_on_them_hide_the_game()
    {
        var panel = new NowOverlay();
        var stage = new CockpitStage().Calm().Topic(NowTopic.None);
        Assert.Equal(0, stage.Draw(panel).Count);
        var quiet = stage.Plan(new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, float.NaN, 4)).Draw(panel);
        Assert.Equal("HOLD | 35 s / 53 s", CockpitStage.TextsOf(quiet));
        Assert.All(quiet.Commands.ToArray(), command => Assert.True(command.Box.Y >= quiet.Height * 6 / 10));
        // The engineer speaks: the middle line comes, the top line stays free.
        var speaks = stage.Says("Hold this pace, you have room.").Draw(panel);
        Assert.Equal("Hold this pace, you have room. | HOLD | 35 s / 53 s", CockpitStage.TextsOf(speaks));
        Assert.All(speaks.Commands.ToArray(), command => Assert.True(command.Box.Y >= quiet.Height * 3 / 10));
        // A topic without more words is one line, and no hole is left between it and the lower one.
        var topic = NowTopic.None with { Kind = NowKind.FasterBehind, Car = 0, Count = 2, Seconds = 8, Value = 1 };
        Assert.Equal((0, quiet.Height), Ground(stage.Says().Topic(topic).Draw(panel)));
        var alone = Ground(new CockpitStage().Calm().Topic(topic).Draw(panel));
        Assert.Equal(0, alone.Top);
        Assert.InRange(alone.Bottom, quiet.Height * 0.4, quiet.Height * 0.55);
        // After six seconds he has read it.
        stage.Says("Hold this pace, you have room.").Draw(panel);
        Assert.Equal("HOLD | 35 s / 53 s", CockpitStage.TextsOf(stage.Run(7).Calm().Topic(NowTopic.None).Draw(panel)));

        static (int Top, int Bottom) Ground(DisplayList list)
        {
            var whole = list.Commands.ToArray().Select(command => command.Box).Aggregate((one, other) => one.Union(other));
            return (whole.Y, whole.Bottom);
        }
    }

    /// <summary>The order takes new tyres also when nobody has planned them but all four cost no time. The panel must not say the opposite.</summary>
    [Theory]
    [InlineData('D', 0, "with new tyres")]
    [InlineData(TyreMark.Unknown, 2, "keep these tyres")]
    [InlineData(TyreMark.Unknown, 4, "with new tyres")]
    public void Under_the_call_for_the_box_stands_what_the_order_says(char planned, int free, string words)
    {
        var stage = new CockpitStage().Calm().Topic(NowTopic.None with { Kind = NowKind.BoxThisLap, Car = 7, Seconds = 25, Value = 62, Trust = Trust.Estimated });
        stage.Plan((24, 24), new StopOption { Stops = [new PlannedStop(24, 62, float.NaN, planned)] });
        TablesStage.Put(stage.Race.Strategy, nameof(StrategyDesk.FreeTyres), free);
        Assert.Equal($"BOX THIS LAP | 62 L | {words}", CockpitStage.TextsOf(stage.Draw(new NowOverlay())));
        // As on the overlays of strategy and fuel, not a whole gallon.
        Assert.Equal($"BOX THIS LAP | 16.4 gal | {words}", CockpitStage.TextsOf(stage.Draw(new NowOverlay(), look: new LookSettings { MetricUnits = false })));
    }

    /// <summary>Everything he has to set in the pit menu of LMU: energy, fuel ratio, tyres.</summary>
    [Theory]
    [InlineData(Trust.Estimated, "NRG 47% | fuel ratio 0.98, with new tyres")]
    [InlineData(Trust.Measured, "NRG 47% | the energy does not last another lap")]
    public void In_LMU_the_call_for_the_box_shows_the_level_after_the_stop(Trust trust, string words)
    {
        var stage = new CockpitStage(Sim.LeMansUltimate).Calm().Topic(NowTopic.None with { Kind = NowKind.BoxThisLap, Car = 7, Seconds = 25, Before = 47, Trust = trust });
        stage.Plan((24, 24), new StopOption { Stops = [new PlannedStop(24, 9, 7, 'M') { FuelAfter = 46, EnergyAfter = 47 }] });
        foreach (var (plan, use) in new[] { (stage.Race.Fuel, 2.87f), (stage.Race.Energy, 2.95f) })
        {
            TablesStage.Put(plan, nameof(ResourcePlan.Available), true);
            TablesStage.Put(plan, nameof(ResourcePlan.PerLap), use);
            TablesStage.Put(plan, nameof(ResourcePlan.LapsLeft), 3 / use);
        }
        Assert.Equal($"BOX THIS LAP | {words}", CockpitStage.TextsOf(stage.Draw(new NowOverlay())));
    }

    /// <summary>With everybody's stops counted the rival may be far behind on the road. "P14 is in reach" would make no sense to the driver in P7.</summary>
    [Fact]
    public void A_rival_whom_only_the_stops_bring_near_is_told_like_that()
    {
        var stage = new CockpitStage(player: 9).Calm().Topic(NowTopic.None);
        var race = stage.Race;
        var places = Enumerable.Range(0, race.Frame.CarCount).Where(car => race.SameClass(car, race.Me)).ToDictionary(race.Standings.PlaceOf);
        var mine = race.Standings.PlaceOf(race.Me);
        var (ahead, behind) = (places[mine - 1], places[mine + 1]);
        var stop = new StopOption { Stops = [new PlannedStop(24, 62, float.NaN, 'D')] };
        Assert.Equal($"PUSH | P{mine - 1} is in reach", Told(GoalReason.CarAheadIsInReach, ahead, stop));
        Assert.Equal($"PUSH | P{mine + 1} is coming", Told(GoalReason.CarBehindIsAThreat, behind, stop));
        Assert.Equal($"PUSH | P{mine + 1} after the stops", Told(GoalReason.CarAheadIsInReach, behind, stop));
        Assert.Equal($"PUSH | P{mine - 1} after the stops", Told(GoalReason.CarBehindIsAThreat, ahead, stop));

        string Told(GoalReason reason, int car, StopOption plan) =>
            CockpitStage.TextsOf(stage.Plan((-1, -1), plan).Plan(new PaceGoal(GoalKind.Push, reason, car, 3, 2, float.NaN, 4)).Draw(new NowOverlay()));
    }

    [Fact]
    public void The_middle_line_belongs_to_the_engineer_as_long_as_he_has_something_to_say()
    {
        var panel = new NowOverlay();
        var fight = NowTopic.None with { Kind = NowKind.Fight, Car = 8, Seconds = 0.8f, Value = 4, Place = new Place(PlaceKind.Turn, 5, "", 0.3f), Trust = Trust.Measured };
        var stage = new CockpitStage().Calm().Topic(fight);
        Assert.Equal("P4 | ahead | 0.8 s | you are quicker in T5", CockpitStage.TextsOf(stage.Draw(panel)));
        Assert.Equal("P4 | ahead | 0.8 s | 62 L and new dry tyres? | TAP | set it", CockpitStage.TextsOf(stage.Says(proposal: "62 L and new dry tyres?", tap: "set it").Draw(panel)));
        // What he has ordered himself waits for his word, not for a button.
        (stage.Context.Card, stage.Context.Tap) = (stage.Context.Card with { Proposal = "30 L, no tyres", ByVoice = true }, "say again");
        Assert.Equal("P4 | ahead | 0.8 s | 30 L, no tyres | SAY | yes", CockpitStage.TextsOf(stage.Draw(panel)));
        Assert.Equal("P4 | ahead | 0.8 s | listening", CockpitStage.TextsOf(stage.Says("He stops first.", listens: true).Draw(panel)));
        // What proves a sentence stands there instead of the sentence, which he has just heard.
        var proof = stage.Run(0.1).Topic(fight).Says("He stops first.", proof: ["gap 6.4 s", "tread 62% (3 laps)"]).Draw(panel);
        Assert.Equal("P4 | ahead | 0.8 s | gap 6.4 s | tread 62% (3 laps)", CockpitStage.TextsOf(proof));
        var inks = proof.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).ToDictionary(command => proof.TextOf(command).ToString(), command => command.Color);
        Assert.NotEqual(inks["gap 6.4 s"], inks["tread 62% (3 laps)"]);
    }

    /// <summary>He asks something right after a sentence. If that came back while the engineer thinks, it would look like the answer.</summary>
    [Fact]
    public void What_was_said_before_his_question_does_not_come_back()
    {
        var (panel, stage) = (new NowOverlay(), new CockpitStage().Calm().Topic(NowTopic.None).Says("He stops first."));
        Assert.Equal("He stops first.", Shown(card => card));
        Assert.Equal("listening", Shown(card => card with { Listening = true }));
        // His own words come while he is still speaking.
        Assert.Equal("listening", Shown(card => card with { Text = "Who stops first?", Clock = stage.Race.Now }));
        Assert.Equal("Who stops first?", Shown(card => card with { Listening = false, Thinking = true }));
        stage.Run(6);
        Assert.Equal("thinking", Shown(card => card));
        Assert.Equal("In two laps.", Shown(card => card with { Thinking = false, Text = "In two laps.", Clock = stage.Race.Now }));
        // The next question has no words of his yet.
        Assert.Equal("listening", Shown(card => card with { Listening = true }));
        Assert.Equal("thinking", Shown(card => card with { Listening = false, Thinking = true }));

        string Shown(Func<EngineerCard, EngineerCard> next)
        {
            stage.Run(0.5).Calm().Topic(NowTopic.None).Context.Card = next(stage.Context.Card);
            return CockpitStage.TextsOf(stage.Draw(panel));
        }
    }

    /// <summary>First the tap goes down to the place of what comes next, then the words take the whole lower line, and after six seconds it is back.</summary>
    [Fact]
    public void A_long_sentence_gets_the_lower_line_as_long_as_it_stands_there()
    {
        var (panel, stage) = (new NowOverlay(), new CockpitStage().Calm().Topic(NowTopic.None));
        stage.Plan(new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, float.NaN, 4), new NextMark(NextKind.LastLap, 41, 41, -1));
        Assert.Equal("Box this lap. Four new tyres and about sixty litres. | HOLD | 35 s / 53 s | TAP | say again",
            CockpitStage.TextsOf(stage.Says("Box this lap. Four new tyres and about sixty litres.", tap: "say again").Draw(panel)));
        Assert.Equal("Hold this pace. Thirty-five seconds to the car ahead and | fifty-three to the one behind. | TAP | say again",
            CockpitStage.TextsOf(stage.Says("Hold this pace. Thirty-five seconds to the car ahead and fifty-three to the one behind.", tap: "say again").Draw(panel)));
        stage.Context.Tap = "";
        Assert.Equal("HOLD | 35 s / 53 s | L41 last lap", CockpitStage.TextsOf(stage.Run(7).Calm().Topic(NowTopic.None).Draw(panel)));
        // Where the corners have no numbers yet, it is still true.
        stage.Plan(new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, float.NaN, 4), new NextMark(NextKind.LowSun, 41, 44, -1, 0.3f));
        Assert.Equal("HOLD | 35 s / 53 s | L41 low sun", CockpitStage.TextsOf(stage.Draw(panel)));
    }

    /// <summary>"L20 last lap" stood there for ten minutes in two recorded races, and he drove 21.</summary>
    [Fact]
    public void When_two_laps_may_be_the_last_one_both_are_shown()
    {
        var (panel, stage) = (new NowOverlay(), new CockpitStage().Calm().Topic(NowTopic.None));
        stage.Plan(new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 35, 53, float.NaN, 4), new NextMark(NextKind.LastLap, 20, 21, -1));
        Assert.Equal("HOLD | 35 s / 53 s | L20\u201321 last lap", CockpitStage.TextsOf(stage.Draw(panel)));
    }

    /// <summary>The first question on the grid is whether anything is wrong. Once the car moves nobody can put it right any more.</summary>
    [Fact]
    public void On_the_grid_stands_whether_all_is_well()
    {
        var (speed, stage) = (0f, new CockpitStage(seconds: 20));
        stage.Game = frame => frame.Player.Speed = speed;
        Assert.Equal("", CockpitStage.TextsOf(stage.Run(1).Draw(new NowOverlay())));      // nobody has looked yet
        stage.Context.CheckUp = new CheckUp([new Finding(false, "The tank is not full", "It could take more.")]);
        Assert.Equal("READY", CockpitStage.TextsOf(stage.Draw(new NowOverlay())));
        stage.Context.CheckUp = new CheckUp([new Finding(true, "Windows saves power", "That slows the game down.")]);
        Assert.Equal("Windows saves power | That slows the game down.", CockpitStage.TextsOf(stage.Draw(new NowOverlay())));
        speed = 20;
        Assert.Equal("", CockpitStage.TextsOf(stage.Run(1).Draw(new NowOverlay())));
        speed = 0;
        Assert.True(stage.Run(60).Race.Session.Racing);
        Assert.Equal("", CockpitStage.TextsOf(stage.Topic(NowTopic.None).Draw(new NowOverlay())));
    }

    /// <summary>In braking zones and corners the driver must not see anything move, except when he has to do something.</summary>
    [Fact]
    public void While_he_is_busy_only_the_topic_changes()
    {
        var (panel, stage, busy, before) = (new NowOverlay(), new CockpitStage(seconds: 200), 0, "");
        var wasBusy = false;
        for (var i = 0; i < 600; i++)
        {
            stage.Says($"Sentence {i}", tap: $"tap {i}").Plan(new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, i, i, float.NaN, 4)).Run(0.1).Topic(NowTopic.None);
            var now = CockpitStage.TextsOf(stage.Draw(panel));
            if (wasBusy && stage.Race.Track.Busy)
            {
                Assert.Equal(before, now);
                busy++;
            }
            (before, wasBusy) = (now, stage.Race.Track.Busy);
        }
        Assert.True(busy > 100 || !stage.Race.Track.Ready);
    }

    /// <summary>He speaks on a straight, but his last word can fall into a row of corners that is longer than any sentence stands.</summary>
    [Fact]
    public void What_was_said_while_he_was_busy_is_there_when_he_looks_again()
    {
        var (panel, busy) = (new NowOverlay(), true);
        var stage = new CockpitStage().Calm();
        stage.Game = frame => frame.Player.Throttle = busy ? 0.2f : frame.Player.Throttle;
        stage.Topic(NowTopic.None).Draw(panel);
        stage.Run(0.5).Says("Box this lap.").Topic(NowTopic.None);
        Assert.True(stage.Race.Track.Busy);
        Assert.Equal("", CockpitStage.TextsOf(stage.Run(9).Topic(NowTopic.None).Draw(panel)));
        busy = false;
        Assert.Equal("Box this lap.", CockpitStage.TextsOf(stage.Calm().Topic(NowTopic.None).Draw(panel)));
        Assert.Equal("", CockpitStage.TextsOf(stage.Run(7).Calm().Topic(NowTopic.None).Draw(panel)));
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Any_name_and_any_class_fits(Sim sim)
    {
        string[] names = ["", "W", "\u5C71\u7530 \u592A\u90CE", "Maximilian-Alexander von und zu Hohenstein-Wittelsbach III", "\u0410\u043B\u0435\u043A\u0441\u0435\u0439 \U0001F3CE", "|||"];
        var stage = new CockpitStage(sim, 90, info => info with
        {
            Drivers = [.. info.Drivers.Select((driver, i) => driver is null ? null : driver with { Name = names[i % names.Length], ClassName = i % 2 == 0 ? "" : names[^(1 + (i % 5))] })],
        });
        var topic = NowTopic.None with { Kind = NowKind.FasterBehind, Count = 12, Seconds = 11, Place = new Place(PlaceKind.StraightAfterTurn, 19, "", 0.6f), Value = 1 };
        for (var car = 0; car < stage.Info.Drivers.Count; car++)
        {
            Assert.Empty(CockpitStage.CutOff(stage.Topic(topic with { Car = car }).Draw(new NowOverlay())));
            stage.Game = frame => frame.Flags = TrackFlags.Blue;
            Assert.Empty(CockpitStage.CutOff(stage.Run(0.4).Draw(new AlertsOverlay())));
        }
    }

    /// <summary>White letters over a white sky are no letters: whatever is written has something dark or coloured of ours behind it.</summary>
    [Fact]
    public void A_see_through_overlay_can_be_read_over_a_bright_sky()
    {
        foreach (var (title, overlay, stage, settings) in All())
        {
            var list = stage.Draw(overlay, 15, new OverlaySettings { SeeThrough = true, Options = settings?.Options ?? [] });
            Assert.Equal(0, list.Background.A);
            var grounds = new List<Box>();
            foreach (var command in list.Commands.ToArray())
            {
                if (command.Kind == DrawKind.Fill) grounds.Add(command.Box);
                var ink = CockpitStage.InkOf(list, command);
                if (command.Kind == DrawKind.Text) Assert.True(grounds.Exists(ground => ground.Intersect(ink) == ink), $"{title}: {list.TextOf(command)}");
            }
        }
    }

    /// <summary>What rivals could read on the stream: the plan is only for the driver. The flags are for everybody, and the tank is left out while plans are hidden.</summary>
    [Fact]
    public void The_plan_stays_with_the_driver()
    {
        Assert.Equal(Audience.DriverOnly, new NowOverlay().Spec.Audience);
        Overlay[] others = [new AlertsOverlay(), new DeltaOverlay(), new RadarOverlay(), new InputsOverlay(), new WindOverlay(), new RpmOverlay()];
        Assert.All(others, overlay => Assert.Equal(Audience.Everybody, overlay.Spec.Audience));
    }

    [Fact]
    public void While_he_arranges_his_screen_each_one_shows_an_example()
    {
        foreach (var overlay in (Overlay[])[new NowOverlay(), new AlertsOverlay(), new RadarOverlay()])
        {
            var stage = new CockpitStage().Topic(NowTopic.None);
            Assert.Equal(0, stage.Draw(overlay).Count);
            stage.Context.Example = true;
            Assert.True(stage.Draw(overlay).Count > 0, overlay.Spec.Id);
        }
        Assert.Equal(4, new CockpitStage().Draw(new DeltaOverlay(), 15, Everything).Commands.ToArray().Count(command => command.Kind == DrawKind.Text) - 1);
    }
}
