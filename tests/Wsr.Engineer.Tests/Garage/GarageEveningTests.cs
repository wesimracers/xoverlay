using System.Runtime.CompilerServices;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Tests.Words;

namespace Wsr.Engineer.Tests.GarageTests;

/// <summary>Whole test evenings: a car with a planted best setup, a driver who feels it, and the engineer in between. The lab prints them: wsr-lab garage.</summary>
public sealed class GarageEveningTests
{
    private const string Bar = "Chassis/FrontBrakes/ArbBlades", Wing = "Chassis/Rear/RearWingAngle";

    /// <summary>Every step of the front bar away from 2 costs a quarter of a second, and the car pushes on the way out.</summary>
    private static CarTruth WantsSoftBar(IReadOnlyDictionary<string, string> values)
    {
        var away = MathF.Abs(GarageStage.NumberOf(values[Bar]) - 2);
        return new CarTruth(0.25f * away, 0.5f * away, Where: FeelingPhase.Exit);
    }

    private static CarTruth WantsLessWing(IReadOnlyDictionary<string, string> values)
    {
        var away = MathF.Abs(GarageStage.NumberOf(values[Wing]) - 5);
        return new CarTruth(0.3f * away, 0.4f * away, Where: FeelingPhase.Exit);
    }

    private static GarageStage Garage(Func<IReadOnlyDictionary<string, string>, CarTruth> truth, string language = "en", Sim sim = Sim.IRacing, bool hears = true) =>
        new(GarageSetups.Gt3(), sim, set: settings => settings.Engineer.Language = language, car: "bmwm4gt3", cars: new CarLibrary(), hears: hears) { Truth = truth };

    /// <summary>What was said while a run was asked for, driven or not felt yet.</summary>
    private static List<Fact> FactsBeforeTheFeeling(GarageStage stage, List<(double At, TestPhase? Phase)> phases) =>
        [.. stage.Line.Heard.Where(heard => phases.Last(known => known.At <= heard.From + 0.01).Phase is TestPhase.Load or TestPhase.Drive or TestPhase.Ask or TestPhase.AskWhere).SelectMany(heard => heard.Call.Line!.Facts)];

    private static List<(double At, TestPhase? Phase)> Follow(GarageStage stage)
    {
        var phases = new List<(double, TestPhase?)> { (0, null) };
        stage.Modules = race =>
        {
            var now = stage.Lab.ForAi().Test?.Phase;
            if (now != phases[^1].Item2) phases.Add((race.Now, now));
        };
        return phases;
    }

    /// <summary>He has said so, and what the driver keeps is on the car, whichever run was the last one.</summary>
    private static void AssertOver(GarageStage stage, GarageDriver driver, string what = "")
    {
        Assert.True(driver.Calls.Contains("test.done"), what + driver.Talk);
        Assert.True(stage.Lab.ForAi().Test is { Phase: TestPhase.Done, IsOnCar: true }, $"{what}\n{driver.Talk}\nOn the car at the end: {stage.Lab.ForAi().Test}");
    }

    // ---- from the first question to the last word ----

    [Theory]
    [InlineData("en", true, Sim.IRacing)]
    [InlineData("en", false, Sim.IRacing)]
    [InlineData("pt-BR", true, Sim.IRacing)]
    [InlineData("pt-PT", true, Sim.LeMansUltimate)]
    [InlineData("es-ES", true, Sim.IRacing)]
    [InlineData("es-419", true, Sim.LeMansUltimate)]
    [InlineData("pt-BR", false, Sim.LeMansUltimate)]
    public void An_evening_ends_with_a_better_car_in_every_language_with_words_or_buttons_alone(string language, bool speaks, Sim sim)
    {
        var stage = Garage(WantsLessWing, language, sim, speaks);
        var phases = Follow(stage);
        var driver = new GarageDriver(stage) { ByButtons = !speaks, Minutes = 60, Wrong = 0 };
        driver.Evening(100);
        var calls = driver.Calls.ToList();
        Assert.Equal(["setup.open", "setup.complaint", "test.when", "setup.origin", "setup.first", "setup.offer", "test.first-run"], calls.Take(7));
        AssertOver(stage, driver);
        Assert.Equal("test.save", calls[^1]);
        Assert.True(GarageStage.NumberOf(stage.Values[Wing]) < 7, driver.Talk);
        // First he feels, then he hears times.
        Assert.DoesNotContain(FactsBeforeTheFeeling(stage, phases), fact => fact.Kind is FactKind.LapTime or FactKind.SecondsPerLap || fact.Path.StartsWith("test.better", StringComparison.Ordinal) || fact.Path.StartsWith("test.worse", StringComparison.Ordinal));
        Assert.DoesNotContain("(The engineer does not understand", driver.Talk, StringComparison.Ordinal);
    }

    [Fact]
    public void What_he_can_show_in_the_time_is_said_before_the_first_lap()
    {
        var stage = Garage(WantsSoftBar);
        var driver = new GarageDriver(stage) { Minutes = 120, Offer = "One, properly." };
        driver.Evening(180);
        var offer = stage.Line.Heard.First(heard => heard.Call.Name == "setup.offer").Text;
        Assert.Contains("one properly, to prove", offer, StringComparison.Ordinal);
        // One is one: every other change would take laps from its proof.
        Assert.Single(stage.Lab.ForAi().Test!.Tried);
        Assert.Equal(0, stage.Laps.Count(lap => lap < 0));
        // A planted quarter of a second for every step is proven in two hours, and he says so in these words and no others.
        var result = stage.Line.Heard.Last(heard => heard.Call.Name == "test.result").Text;
        Assert.Contains("better", result, StringComparison.Ordinal);
        Assert.DoesNotContain("early", result, StringComparison.Ordinal);
    }

    [Fact]
    public void A_quick_test_is_called_a_direction_and_never_a_proof()
    {
        var stage = Garage(WantsLessWing);
        new GarageDriver(stage) { Wrong = 0 }.Evening(80);
        Assert.All(stage.Line.Heard.Where(heard => heard.Call.Name is "setup.offer" or "test.result"), heard =>
            Assert.True(heard.Text.Contains("direction", StringComparison.Ordinal) || heard.Text.Contains("no proof", StringComparison.Ordinal) || heard.Text.Contains("more laps", StringComparison.Ordinal) || heard.Text.Contains("laps more", StringComparison.Ordinal)
                || heard.Text.Contains("likely", StringComparison.OrdinalIgnoreCase) || heard.Text.Contains("probably", StringComparison.OrdinalIgnoreCase), heard.Text));
        Assert.DoesNotContain(stage.Line.Heard, heard => heard.Text.Contains("proven", StringComparison.OrdinalIgnoreCase));
    }

    // ---- what goes wrong ----

    [Fact]
    public void A_forgotten_change_one_too_many_and_a_lost_lap_are_noticed()
    {
        var stage = Garage(WantsSoftBar);
        var driver = new GarageDriver(stage) { Minutes = 90, Trouble = new() { [1] = "slow lap", [2] = "forgets", [5] = "more" } };
        driver.Evening(130);
        Assert.Contains("test.lost", driver.Calls);
        Assert.Contains("test.wrong", driver.Calls);
        // The rear bar that nobody has asked for is seen and said once.
        Assert.Single(driver.Calls, call => call == "test.also");
        AssertOver(stage, driver);
    }

    [Fact]
    public void Something_else_turned_on_the_way_back_comes_on_the_list_before_he_drives_for_nothing()
    {
        const string rearBar = "Chassis/Rear/ArbBlades";
        var stage = Garage(WantsSoftBar);
        var driver = new GarageDriver(stage) { Minutes = 45, Trouble = new() { [3] = "more" } };
        driver.Evening(90);
        AssertOver(stage, driver);
        Assert.Contains("Rear anti-roll bar 4 -> 3", driver.Talk, StringComparison.Ordinal);
        Assert.Equal("3", stage.Values[rearBar]);
    }

    [Theory]
    [InlineData("last-lap")]
    [InlineData("best-lap")]
    public void Who_asks_for_his_lap_time_too_early_hears_when_he_gets_it(string question)
    {
        var stage = Garage(WantsSoftBar);
        var asked = false;
        stage.LapEnds = null;
        var driver = new GarageDriver(stage) { Minutes = 45 };
        stage.Modules = race =>
        {
            if (asked || stage.Lab.ForAi().Test is not { Run: 2, Phase: TestPhase.Drive, Laps: 1 }) return;
            asked = true;
            stage.Director.Handle(new AppCommand(CommandKind.QuickAsk, question), race);
        };
        driver.Evening(90);
        Assert.True(asked);
        Assert.Contains("You get the times when you've told me how it feels.", driver.Talk, StringComparison.Ordinal);
    }

    [Fact]
    public void After_three_useless_changes_he_stops_changing_the_car()
    {
        var stage = Garage(static _ => new CarTruth(0, 0.6f, Where: FeelingPhase.Exit));
        var driver = new GarageDriver(stage) { Minutes = 200, Wrong = 0 };
        driver.Evening(280);
        Assert.Single(driver.Calls, call => call == "test.stop-changing");
        AssertOver(stage, driver);
        // The last one is off the car again.
        Assert.DoesNotContain(driver.Talk.Split('\n').SkipWhile(line => !line.Contains("leave the car alone", StringComparison.Ordinal)), line => line.Contains("I'd", StringComparison.Ordinal) && !line.Contains("leave the car alone", StringComparison.Ordinal));
    }

    [Fact]
    public void Who_says_no_is_asked_what_he_wants_instead_and_who_says_later_is_left_alone()
    {
        var stage = Garage(WantsSoftBar);
        stage.Until(() => stage.Said.Contains("setup.open"), 60);
        stage.Live(3);
        Assert.True(stage.Tell("Not today."));
        stage.Live(8);
        Assert.Equal("setup.later", stage.Said.Last());
        stage.Live(600);
        Assert.DoesNotContain(stage.Said.SkipWhile(call => call != "setup.later").Skip(1), call => call.StartsWith("setup.", StringComparison.Ordinal) || call.StartsWith("test.", StringComparison.Ordinal));
        // But he comes when he is called.
        Assert.True(stage.Tell("Let's test the setup."));
        stage.Live(5);
        Assert.Equal("setup.time", stage.Said.Last());
    }

    [Theory]
    [InlineData("en", "Gap behind?", "It's the rear.")]
    [InlineData("pt-BR", "E atrás?", "A traseira.")]
    [InlineData("pt-PT", "Diferença para o de trás?", "Atrás.")]
    [InlineData("es-ES", "¿Y el de detrás?", "Detrás.")]
    [InlineData("es-419", "¿A cuánto está el de atrás?", "La cola.")]
    public void The_rear_is_an_answer_when_he_was_asked_and_else_the_car_behind(string language, string question, string answer)
    {
        var stage = Garage(WantsSoftBar, language);
        stage.Until(() => stage.Said.Contains("setup.open"), 60);
        stage.Live(4);
        Assert.True(stage.Tell(question));
        stage.Live(6);
        Assert.Equal("answer.gap-behind", stage.Said.Last());
        stage.Tell("45");
        stage.Until(() => stage.Said.Last() == "setup.complaint", 10);
        stage.Live(5);
        Assert.True(stage.Tell(answer));
        stage.Live(6);
        Assert.Equal("test.when", stage.Said.Last());
    }

    // ---- a bought setup ----

    /// <summary>Everything a brain could get to see in this moment.</summary>
    private static string AllThatLeaves(GarageStage stage)
    {
        var rules = new PictureRules(new Units(true, true), Names: false, BoughtSetups: stage.Settings.SetupLab.BoughtSetupsAllowed, stage.Lab.Shelf);
        var all = stage.Desk.Knows.Picture(stage.Race, rules).ToJson();
        foreach (var about in new[] { "setup_on_the_car", "what_to_change", "test_results", "what_he_felt" })
            all += stage.Desk.Knows.LookUpAsync(new ToolCall("1", "get_setup", $$"""{"about":"{{about}}","complaint":"understeer","where":"exit"}"""), stage.Race, rules, CancellationToken.None).GetAwaiter().GetResult().ToJson();
        return all;
    }

    [Theory]
    [InlineData("I bought it.")]
    [InlineData("I can't tell.")]
    [InlineData("It's not my own.")]
    public void Nothing_of_a_bought_or_unknown_setup_is_ever_said_or_given_to_a_brain(string origin)
    {
        var stage = Garage(WantsSoftBar);
        var seen = new List<string>();
        var next = 0.0;
        stage.Modules = race =>
        {
            if (race.Now < next || !stage.Said.Contains("setup.offer")) return;
            next = race.Now + 90;
            seen.Add(AllThatLeaves(stage));
        };
        var driver = new GarageDriver(stage) { Origin = origin, Minutes = 60 };
        driver.Evening(110);
        AssertOver(stage, driver);
        Assert.True(seen.Count > 10);
        var said = string.Join('\n', stage.Line.Heard.Select(heard => heard.Text));
        var facts = string.Join('\n', stage.Line.Heard.SelectMany(heard => heard.Call.Line!.Facts).Select(fact => $"{fact.Path} {fact.Text}"));
        // The list on the card of this PC names them, nothing else does.
        foreach (var secret in new[] { "anti-roll", "roll bar", "front bar", "rear wing", "ride height", "preload", "230", "N/mm", "52.5", "\"4\"", "blades" })
            Assert.DoesNotContain([said, facts, .. seen], text => text.Contains(secret, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void With_the_switch_on_a_bought_setup_is_as_open_as_his_own()
    {
        var stage = Garage(WantsSoftBar);
        stage.Settings.SetupLab.BoughtSetupsAllowed = true;
        stage.Lab.Apply(stage.Settings.SetupLab);
        var driver = new GarageDriver(stage) { Origin = "I bought it.", Minutes = 60 };
        driver.Evening(110);
        Assert.Contains("rear_wing", AllThatLeaves(stage), StringComparison.Ordinal);
        Assert.Contains(stage.Line.Heard, heard => heard.Call.Name == "test.change" && heard.Text.Contains("wing", StringComparison.Ordinal));
    }

    [Fact]
    public void As_long_as_he_has_not_said_how_it_feels_no_brain_gets_his_times()
    {
        var stage = Garage(WantsSoftBar);
        var driver = new GarageDriver(stage) { Minutes = 60 };
        List<string> before = [];
        var rules = new PictureRules(new Units(true, true), Names: false, BoughtSetups: false, stage.Lab.Shelf);
        string LookUp(string name, string about) => stage.Desk.Knows.LookUpAsync(new ToolCall("1", name, about), stage.Race, rules, CancellationToken.None).GetAwaiter().GetResult().ToJson();
        stage.Modules = race =>
        {
            if (race.Target.Lap is null) race.Target.Choose(race.Target.Own);
            if (before.Count >= 12 || stage.Lab.ForAi().Test is not { Run: > 1, Phase: TestPhase.Ask }) return;
            Assert.NotNull(race.Target.Lap);
            before.Add(stage.Desk.Knows.Picture(race, rules).ToJson());
            before.Add(LookUp("compare_target", """{"corner":0}"""));
            before.Add(LookUp("list_laps", """{"car":"me","count":10}"""));
            before.Add(LookUp("get_car", """{"car":"me"}"""));
            before.Add(LookUp("get_field", """{"class":"mine","from_place":1,"count":10}"""));
            before.Add(LookUp("get_setup", """{"about":"test_results"}"""));
        };
        driver.Evening(100);
        Assert.Equal(12, before.Count);
        // Not in other words either: "your last lap was your best", "you lose three tenths against your target".
        foreach (var hint in new[] { "last_lap_is_best", "pace_trend", "has_fastest_lap", "best_lap", "against_target", "target_corner" }) Assert.All(before, sheet => Assert.DoesNotContain(hint, sheet, StringComparison.Ordinal));
        Assert.All(before, sheet => Assert.DoesNotContain("lap_time\"", sheet, StringComparison.Ordinal));
        Assert.All(before, sheet => Assert.DoesNotContain("better_by", sheet, StringComparison.Ordinal));
        Assert.All(before, sheet => Assert.Contains("lap_times\":\"not given now", sheet, StringComparison.Ordinal));
        // The test is over, and so is the silence.
        Assert.Contains("best_lap_time\"", stage.Desk.Knows.Picture(stage.Race, rules).ToJson(), StringComparison.Ordinal);
        Assert.Contains("against_target", stage.Desk.Knows.Picture(stage.Race, rules).ToJson(), StringComparison.Ordinal);
        Assert.Contains("_time\"", LookUp("list_laps", """{"car":"me","count":10}"""), StringComparison.Ordinal);
    }

    /// <summary>With a new setup on trial. On the first run, with the car he knows, he gets his times.</summary>
    [Fact]
    public void Whoever_asks_for_his_times_before_he_has_said_how_it_feels_is_asked_to_wait()
    {
        var stage = Garage(WantsSoftBar);
        var driver = new GarageDriver(stage) { Minutes = 60 };
        driver.Evening(100, until: () => stage.Lab.ForAi().Test is { Run: 1, Phase: TestPhase.Drive });
        Assert.Equal("answer.last-lap", Answer("What was my last lap?"));
        driver.Evening(100, until: () => stage.Lab.ForAi().Test is { Run: > 1, Phase: TestPhase.Drive });
        foreach (var question in new[] { "What was my last lap?", "Where am I losing time?", "How far am I from the target?", "How does he take turn five?" }) Assert.Equal((question, "test.no-times"), (question, Answer(question)));

        string Answer(string question)
        {
            var before = stage.Line.Heard.Count;
            Assert.True(stage.Tell(question), question);
            string? answer = null;
            Assert.True(stage.Until(() => (answer = stage.Said.Skip(before).FirstOrDefault(call => call == "test.no-times" || call.StartsWith("answer.", StringComparison.Ordinal))) is not null, 30), question);
            return answer!;
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_found")]
    private static extern ref TargetComparison FoundOf(TargetBoard board);

    /// <summary>In a test the car is on trial and not the driver: what he loses against his target lap is a time like any other.</summary>
    [Fact]
    public void As_long_as_he_tests_a_setup_nobody_tells_him_by_himself_what_he_loses_against_his_target_lap()
    {
        var stage = Garage(WantsSoftBar);
        // What stands out after every lap, whatever he does. The other notices have less to say then.
        List<TargetCorner>? found = null;
        var lap = -1;
        var phases = new List<(double At, TestPhase? Phase)> { (0, null) };
        stage.Modules = race =>
        {
            var now = stage.Lab.ForAi().Test?.Phase;
            if (now != phases[^1].Phase) phases.Add((race.Now, now));
            if (race.Track.Corners.Count == 0 || race.Me < 0) return;
            if (race.Frame.PlayerCar.LapsCompleted != lap)
            {
                lap = race.Frame.PlayerCar.LapsCompleted;
                found = [.. race.Track.Corners.Take(3).Select(corner => new TargetCorner(corner, 0.4f, 0.4f, 15, 0, 0, 3, 3, TargetCause.BrakesLater, 8) { Clear = true })];
            }
            Planted.Set(race.Track, nameof(TrackModel.Corners), (IReadOnlyList<Corner>)[.. race.Track.Corners.Select(corner => corner with { Official = corner.Number })]);
            race.Target.Choose(race.Target.Own);
            FoundOf(race.Target) = new TargetComparison(found!, found!, [], 0, null);
        };
        new GarageDriver(stage) { Minutes = 60 }.Evening(100);
        // The time of a lap, the corner that has cost most, and what to do there.
        static bool TellsLoss(string call) => call.StartsWith("lap.", StringComparison.Ordinal) || call.StartsWith("tip.", StringComparison.Ordinal) || call.StartsWith("coach", StringComparison.Ordinal);
        var told = stage.Director.Calls.All.Where(note => TellsLoss(note.Call)).ToList();
        Assert.True(told.Exists(note => note.Why.StartsWith("a setup test was running", StringComparison.Ordinal)), string.Join("\n", stage.Director.Calls.All.Select(note => $"{note.Clock:0} {note.Call} {note.Fate} {note.Why}")));
        Assert.DoesNotContain(stage.Line.Heard, heard => TellsLoss(heard.Call.Name) && phases.Last(known => known.At <= heard.From + 0.01).Phase is TestPhase.Load or TestPhase.Drive or TestPhase.Ask or TestPhase.AskWhere);
    }

    [Fact]
    public void As_long_as_there_is_nothing_to_say_the_race_thread_gets_no_garbage()
    {
        var stage = Garage(WantsSoftBar);
        new GarageDriver(stage) { Minutes = 45 }.Evening(80);
        Assert.True(stage.Quiet.Frames > 20_000 && stage.Quiet.Dear < stage.Quiet.Frames / 100, $"{stage.Quiet.Dear} of {stage.Quiet.Frames} frames");
    }

    // ---- anything can happen ----

    /// <summary>More of them for a long check: WSR_EVENINGS=500. WSR_EVENING=37 begins with that one.</summary>
    private static readonly int Evenings = Number("WSR_EVENINGS", 12), First = Number("WSR_EVENING", 0);

    private static int Number(string variable, int usual) => int.TryParse(Environment.GetEnvironmentVariable(variable), out var number) ? number : usual;

    /// <summary>He says anything at any moment and hits any button, also twice, also at 250 km/h, in every game and session.</summary>
    [Fact]
    public void Whatever_he_says_and_presses_at_the_worst_moment_he_can_begin_a_test_afterwards()
    {
        var faults = new List<string>();
        // Other tests run beside this one, and some of them break things on purpose.
        void Read(string line)
        {
            if (line.Contains(" error ", StringComparison.Ordinal) && (line.Contains("at Wsr.Engineer.Garage.", StringComparison.Ordinal) || line.Contains("at Wsr.Core.Setup.", StringComparison.Ordinal))) faults.Add(line);
        }
        // The last ones hold words that nobody knows.
        List<string[]>[] all = [[.. Picture.Lines("said.txt")], [.. Picture.Lines("heard.txt")], [.. Picture.Lines("puzzles.txt")]];
        CommandKind[] buttons = [CommandKind.Confirm, CommandKind.Dismiss, CommandKind.NextTestStep, CommandKind.BetterThanBefore, CommandKind.SameAsBefore, CommandKind.WorseThanBefore];
        Log.Written += Read;
        try
        {
            for (var seed = First; seed < First + Evenings; seed++)
            {
                var random = new Random(seed);
                T One<T>(params T[] all) => all[random.Next(all.Length)];
                var (language, kind, sim) = (One("en", "pt-BR", "pt-PT", "es-ES", "es-419"), One(SessionKind.Testing, SessionKind.Practice, SessionKind.Race), One(Sim.IRacing, Sim.LeMansUltimate, Sim.RFactor2));
                var stage = new GarageStage(sim == Sim.RFactor2 ? [] : GarageSetups.Gt3(), sim, kind, settings => settings.Engineer.Language = language, car: "bmwm4gt3", cars: new CarLibrary()) { Truth = sim == Sim.RFactor2 ? static _ => default : WantsLessWing };
                var story = new List<string> { $"evening {seed}: {language} {kind} {sim}" };
                for (var step = 0; step < 120; step++)
                {
                    var (what, from) = (random.Next(11), stage.Line.Heard.Count);
                    if (what < 4)
                    {
                        var words = One([.. all[One(0, 0, 0, 1, 2)].Where(line => line[0][..2] == language[..2])])[1];
                        story.Add($"\"{words}\" {(stage.Tell(words) ? "" : "(not taken)")}");
                    }
                    else if (what < 7 && One(buttons) is var button)
                    {
                        for (var times = One(1, 1, 2, 3); times > 0; times--) stage.Press(button);
                        story.Add($"presses {button}");
                    }
                    else if (what == 7 && sim != Sim.RFactor2) stage.Change((Wing, $"{random.Next(3, 9)} degrees"), ("TiresAero/AeroBalanceCalc/RearWingAngle", $"{random.Next(3, 9)} degrees"));
                    else if (what == 8)
                    {
                        if (random.Next(5) > 0) continue;
                        stage.NextSession();
                        story.Add("(The next session begins.)");
                    }
                    else if (stage.Drives) stage.ComeIn();
                    else stage.GoOut();
                    var hadTold = stage.Lab.ForAi().Test is not { Run: > 1, Phase: TestPhase.Drive or TestPhase.Ask or TestPhase.AskWhere };
                    stage.Live(One(0.3, 2, 10, 60, 200));
                    story.AddRange(stage.Line.Heard.Skip(from).Select(heard => $"    {heard.Call.Name}: {heard.Text}"));
                    if (!hadTold && stage.Lab.ForAi().Test is { Run: > 1, Phase: TestPhase.Drive or TestPhase.Ask or TestPhase.AskWhere })
                        Assert.DoesNotContain(stage.Line.Heard.Skip(from).SelectMany(heard => heard.Call.Line!.Facts), fact => fact.Kind is FactKind.LapTime or FactKind.SecondsPerLap);
                }
                Assert.True(faults.Count == 0, $"{string.Join('\n', faults)}\n{string.Join('\n', story)}");
                if (!story.Contains("(The next session begins.)")) Assert.False(stage.Said.SkipWhile(call => call != "setup.later").Contains("setup.open"), string.Join('\n', story));
                if (kind == SessionKind.Race || sim == Sim.RFactor2) continue;
                // And now he comes to his senses.
                if (stage.Drives) stage.ComeIn();
                stage.Lab.Stop();
                stage.IsOwn();
                stage.Live(200);
                stage.Tell(language switch { "en" => "Let's test the setup, I have 45 minutes and it pushes on exit.", "pt-BR" => "Vamos testar o acerto, tenho 45 minutos e sai de frente na saída.", "pt-PT" => "Vamos testar a afinação, tenho 45 minutos e foge de frente à saída.", _ => "Quiero probar el reglaje, tengo 45 minutos y subvira a la salida." });
                stage.Live(25);
                Assert.True(stage.Said.Last() == "setup.offer", $"{string.Join('\n', story)}\nat the end: {string.Join(", ", stage.Said.TakeLast(5))}");
            }
        }
        finally
        {
            Log.Written -= Read;
        }
    }

    [Fact]
    public void Whatever_a_driver_does_the_evening_goes_on_and_nothing_is_said_twice_in_a_row()
    {
        var faults = new List<string>();
        var here = Environment.CurrentManagedThreadId;
        // Other tests run at the same time, and two of them plant a fault in their director.
        void Read(string line)
        {
            if (Environment.CurrentManagedThreadId == here && line.Contains(" error ", StringComparison.Ordinal) && line.Contains("director", StringComparison.Ordinal)) faults.Add(line);
        }
        Log.Written += Read;
        try
        {
            for (var seed = First; seed < First + Evenings; seed++)
            {
                var random = new Random(seed);
                T One<T>(params T[] all) => all[random.Next(all.Length)];
                var truth = One<Func<IReadOnlyDictionary<string, string>, CarTruth>>(WantsSoftBar, WantsLessWing, static _ => new CarTruth(0.2f, 0.5f), static _ => new CarTruth(0, 0, 0.03f, FeelingPhase.Entry), static _ => default);
                var (language, sim, speaks, minutes) = (One("en", "pt-BR", "pt-PT", "es-ES", "es-419"), One(Sim.IRacing, Sim.LeMansUltimate), random.Next(3) > 0, One(15, 30, 45, 60, 90, 120, 200));
                var stage = Garage(truth, language, sim, speaks);
                var phases = Follow(stage);
                var driver = new GarageDriver(stage)
                {
                    ByButtons = !speaks, Minutes = minutes, Offer = One("Quick.", "One, properly."), Origin = One("It's my own.", "I bought it.", "I can't tell."), Complaint = One("It pushes.", "The rear steps out."), IsBefore = One<bool?>(true, false, null),
                    Wrong = 0.3f, Trouble = Enumerable.Range(1, 12).Where(_ => random.Next(4) == 0).ToDictionary(at => at, _ => One("slow lap", "forgets", "more")),
                    Decisions = Enumerable.Range(1, 12).ToDictionary(at => at, _ => One("Yes.", "Yes.", "Keep it.", "Once more.", "Go back.")),
                };
                driver.Evening(minutes + 100);
                var what = $"evening {seed}: {language} {sim} {(speaks ? "words" : "buttons")} {minutes} minutes\n{driver.Talk}";
                if (driver.Calls.LastOrDefault() is not ("setup.later" or "setup.none" or "setup.no-time")) AssertOver(stage, driver, what);
                Assert.DoesNotContain(FactsBeforeTheFeeling(stage, phases), fact => fact.Kind is FactKind.LapTime or FactKind.SecondsPerLap);
                foreach (var (before, now) in stage.Line.Heard.Zip(stage.Line.Heard.Skip(1)))
                    Assert.False(before.Text == now.Text && now.From - before.Until < 60, $"\"{now.Text}\" twice\n{what}");
            }
        }
        finally
        {
            Log.Written -= Read;
        }
        Assert.Empty(faults);
    }
}
