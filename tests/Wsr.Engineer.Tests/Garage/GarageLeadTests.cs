using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.GarageTests;

/// <summary>He leads: he asks how the car feels, brings one thing after the other when it is in the pits, and knows a fixed setup.</summary>
public sealed class GarageLeadTests
{
    private const string Bar = "Chassis/FrontBrakes/ArbBlades", Wing = "Chassis/Rear/RearWingAngle";

    /// <summary>Every degree of rear wing away from 5 costs three tenths, and the car pushes on the way out.</summary>
    private static CarTruth WantsLessWing(IReadOnlyDictionary<string, string> values)
    {
        var away = MathF.Abs(GarageStage.NumberOf(values[Wing]) - 5);
        return new CarTruth(0.3f * away, 0.4f * away, Where: FeelingPhase.Exit);
    }

    private static GarageStage Garage(string language = "en", Sim sim = Sim.IRacing, SessionKind kind = SessionKind.Practice, bool hears = true, bool isFixed = false, Func<IReadOnlyDictionary<string, string>, CarTruth>? truth = null) =>
        new(GarageSetups.Gt3(), sim, kind, settings => settings.Engineer.Language = language, car: "bmwm4gt3", cars: new CarLibrary(), hears: hears, isFixed: isFixed) { Truth = truth ?? WantsLessWing };

    private static string Story(GarageStage stage) => string.Join('\n', stage.Line.Heard.Select(heard => $"{heard.From:0.0} {heard.Call.Name}: {heard.Text}"));

    /// <summary>He drives until he has heard this.</summary>
    private static void Hear(GarageStage stage, string call, int from = 0, double within = 60)
    {
        Assert.True(stage.Until(() => stage.Said.Skip(from).Contains(call) && stage.Line.State == LineState.Silent, within), $"No {call} in\n{Story(stage)}");
        stage.Live(1);
    }

    private static void Say(GarageStage stage, string words, string answer, double within = 60)
    {
        var from = stage.Line.Heard.Count;
        Assert.True(stage.Tell(words), $"\"{words}\" is not understood in\n{Story(stage)}");
        Hear(stage, answer, from, within);
    }

    private static string Text(GarageStage stage, string call) => stage.Line.Heard.Last(heard => heard.Call.Name == call).Text;

    private static TestForAi Test(GarageStage stage) => stage.Lab.ForAi().Test!;

    /// <summary>Out for three clean laps, and he has heard the question.</summary>
    private static GarageStage Asked(string language = "en", Sim sim = Sim.IRacing, bool hears = true)
    {
        var stage = Garage(language, sim, hears: hears);
        stage.IsOwn();
        stage.GoOut();
        Hear(stage, "lead.ask", within: 900);
        return stage;
    }

    private static void DoTheList(GarageStage stage)
    {
        stage.Change([.. stage.Desk.Card.Steps.SelectMany(step => GarageSetups.PathsOf(step.Text, stage.Values).Select(path => (path, step.To.Replace("about ", "", StringComparison.Ordinal))))]);
        stage.Live(8);
    }

    // ---- the question ----

    [Theory]
    [InlineData(SessionKind.Practice)]
    [InlineData(SessionKind.Testing)]
    public void After_three_clean_laps_he_asks_how_the_car_feels_and_only_once(SessionKind kind)
    {
        var stage = Garage(kind: kind);
        stage.Live(60);
        stage.GoOut();
        Hear(stage, "lead.ask", within: 900);
        // The lap out of the pits and three more.
        Assert.InRange(stage.Laps.Count, 3, 4);
        Assert.EndsWith("?", Text(stage, "lead.ask"), StringComparison.Ordinal);
        Say(stage, "It's fine.", "lead.fine");
        stage.Live(1200);
        stage.ComeIn();
        stage.Live(60);
        Assert.Single(stage.Said, call => call == "lead.ask");
        // Only a test session begins with the question how long he has.
        Assert.Equal(kind == SessionKind.Testing ? 1 : 0, stage.Said.Count(call => call == "setup.open"));
        Assert.DoesNotContain(stage.Said, call => (call.StartsWith("setup.", StringComparison.Ordinal) && call != "setup.open") || call.StartsWith("test.", StringComparison.Ordinal));
    }

    /// <summary>He wants to be asked how long he has when the session begins. Then he is sent out, and what the engineer brings fits into that time.</summary>
    [Theory]
    [InlineData("An hour.", 3)]
    [InlineData("Ten minutes.", 1)]
    public void What_he_brings_fits_into_the_time_that_he_was_told_at_the_start(string time, int most)
    {
        var stage = Garage(kind: SessionKind.Testing);
        stage.IsOwn();
        Hear(stage, "setup.open", within: 15);
        Say(stage, time, "lead.time");
        Assert.Contains("three laps", Text(stage, "lead.time"), StringComparison.Ordinal);
        stage.GoOut();
        Hear(stage, "lead.ask", within: 900);
        Say(stage, "It pushes on exit.", "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        Assert.InRange(Test(stage).Runs - 1, 1, most);
    }

    /// <summary>Whoever says at the start what bothers him has driven the car before: he gets the first thing at once.</summary>
    [Fact]
    public void A_complaint_beside_the_time_is_worked_on_at_once()
    {
        var stage = Garage(kind: SessionKind.Testing);
        stage.IsOwn();
        Hear(stage, "setup.open", within: 15);
        Say(stage, "45 minutes, and it pushes on exit.", "lead.why");
        Assert.DoesNotContain("lead.time", stage.Said);
    }

    [Theory]
    [InlineData("en", "Not now.")]
    [InlineData("en", "All good.")]
    [InlineData("en", "Good.")]
    [InlineData("en", "I'm busy.")]
    [InlineData("en", "Don't ask me now.")]
    [InlineData("en", "I don't want to change anything.")]
    [InlineData("pt-BR", "Tá bom.")]
    [InlineData("pt-BR", "Tá de boa.")]
    [InlineData("pt-BR", "Tô ocupado.")]
    [InlineData("pt-BR", "Agora não.")]
    [InlineData("pt-PT", "Está bom.")]
    [InlineData("pt-PT", "Mais tarde.")]
    [InlineData("es-ES", "Va bien.")]
    [InlineData("es-ES", "Ahora no.")]
    [InlineData("es-ES", "No me preguntes.")]
    [InlineData("es-419", "Está bien.")]
    [InlineData("es-419", "Estoy ocupado.")]
    [InlineData("es-419", "Luego.")]
    public void Fine_and_not_now_end_it_for_this_session(string language, string said)
    {
        var stage = Asked(language);
        Say(stage, said, "lead.fine");
        stage.ComeIn();
        stage.Live(90);
        Assert.Equal("lead.fine", stage.Said.Last());
        Assert.Null(stage.Lab.ForAi().Test);
        // In the next session he asks again.
        stage.NextSession(SessionKind.Practice);
        stage.GoOut();
        Hear(stage, "lead.ask", stage.Line.Heard.Count, within: 900);
    }

    /// <summary>Whoever wants quiet has answered as well, also when it is an order to the whole engineer.</summary>
    [Theory]
    [InlineData("en", "Be quiet.")]
    [InlineData("en", "Shut up.")]
    [InlineData("en", "Leave me alone.")]
    [InlineData("pt-BR", "Fica quieto.")]
    [InlineData("pt-PT", "Está calado.")]
    [InlineData("pt-BR", "Me deixa em paz.")]
    [InlineData("es-ES", "Cállate.")]
    [InlineData("es-419", "Déjame en paz.")]
    public void Whoever_wants_quiet_is_not_asked_again_in_the_garage(string language, string said)
    {
        var stage = Asked(language);
        Say(stage, said, "radio.quiet");
        stage.ComeIn();
        stage.Live(120);
        stage.GoOut();
        stage.Live(400);
        stage.ComeIn();
        stage.Live(60);
        Assert.Single(stage.Said, call => call == "lead.ask");
        Assert.Null(stage.Lab.ForAi().Test);
    }

    /// <summary>It was the engineer's idea, so it ends wherever they are in it, and nobody comes back to it in the garage.</summary>
    [Theory]
    [InlineData("test.when", "Not now.", "lead.fine")]
    [InlineData("test.when", "Enough.", "lead.fine")]
    [InlineData("lead.come-in", "Not now.", "lead.fine")]
    [InlineData("lead.come-in", "Enough.", "lead.fine")]
    [InlineData("lead.come-in", "Be quiet.", "radio.quiet")]
    [InlineData("lead.why", "Not now.", "lead.done")]
    [InlineData("lead.why", "Be quiet.", "radio.quiet")]
    [InlineData("lead.on", "Not now.", "lead.fine")]
    [InlineData("lead.how", "Enough.", "lead.fine")]
    [InlineData("lead.how", "Be quiet.", "radio.quiet")]
    public void Whoever_does_not_want_it_any_more_is_left_alone_at_every_step(string at, string said, string answer)
    {
        var stage = Asked();
        LeadTo(stage, at);
        Say(stage, said, answer);
        var from = stage.Line.Heard.Count;
        ComeInTwice(stage);
        Assert.DoesNotContain(stage.Said.Skip(from), IsAboutSetup);
        Assert.Empty(stage.Desk.Card.Steps);
    }

    /// <summary>On the track "not now" only says that he has his hands full. When he stands he has time, and when he does not want it there either, that was it.</summary>
    [Fact]
    public void Who_cannot_say_now_how_it_is_is_asked_once_more_when_he_stands()
    {
        var stage = Asked();
        LeadTo(stage, "lead.how");
        Say(stage, "Not now.", "radio.copy");
        var from = stage.Line.Heard.Count;
        stage.ComeIn();
        Hear(stage, "lead.how", from);
        Say(stage, "Not now.", "lead.fine");
        from = stage.Line.Heard.Count;
        ComeInTwice(stage);
        Assert.DoesNotContain(stage.Said.Skip(from), IsAboutSetup);
    }

    /// <summary>He says that it pushes and does all that he is asked, up to this call.</summary>
    private static void LeadTo(GarageStage stage, string call)
    {
        Say(stage, "It pushes.", "test.when");
        if (call == "test.when") return;
        Say(stage, "After.", "lead.come-in");
        if (call == "lead.come-in") return;
        stage.ComeIn();
        Hear(stage, "lead.why");
        if (call == "lead.why") return;
        DoTheList(stage);
        Hear(stage, "lead.on");
        if (call == "lead.on") return;
        stage.GoOut();
        Hear(stage, call, within: 900);
    }

    private static void ComeInTwice(GarageStage stage)
    {
        for (var i = 0; i < 2; i++)
        {
            stage.Live(400);
            stage.ComeIn();
            stage.Live(90);
            stage.GoOut();
        }
    }

    private static bool IsAboutSetup(string call) => call.Split('.')[0] is "lead" or "test" or "setup";

    /// <summary>He may have had his hands full. In the garage he has time, and then he is left alone.</summary>
    [Fact]
    public void Who_does_not_answer_on_the_track_is_asked_once_more_when_he_stands()
    {
        var stage = Asked();
        stage.Live(300);
        stage.ComeIn();
        stage.Live(15);
        Assert.Equal(2, stage.Said.Count(call => call == "lead.ask"));
        stage.Live(400);
        stage.GoOut();
        stage.Live(500);
        stage.ComeIn();
        stage.Live(30);
        Assert.Equal(2, stage.Said.Count(call => call == "lead.ask"));
    }

    [Fact]
    public void Whoever_cannot_answer_and_whoever_races_is_not_asked()
    {
        foreach (var (kind, hears) in new[] { (SessionKind.Practice, false), (SessionKind.Race, true), (SessionKind.Qualifying, true) })
        {
            var stage = Garage(kind: kind, hears: hears);
            if (!hears) stage.Settings.Buttons.Always.Clear();
            stage.GoOut();
            stage.Live(800);
            Assert.DoesNotContain("lead.ask", stage.Said);
        }
    }

    /// <summary>What was measured makes a better question, and his answer decides.</summary>
    [Theory]
    [InlineData("Yes.", true)]
    [InlineData("No.", false)]
    public void When_the_rear_steps_out_again_and_again_he_asks_whether_he_feels_it_too(string said, bool isFelt)
    {
        var stage = Garage(truth: static _ => new CarTruth(0, 0, 0.12f, FeelingPhase.Exit));
        stage.IsOwn();
        stage.GoOut();
        Hear(stage, "lead.ask", within: 900);
        Assert.Matches("rear .* in (slow|medium|fast) corners", Text(stage, "lead.ask"));
        Say(stage, said, isFelt ? "lead.come-in" : "lead.fine");
        if (!isFelt) return;
        stage.ComeIn();
        Hear(stage, "lead.why", stage.Line.Heard.Count);
        Assert.Contains("a calmer rear", Text(stage, "lead.why"), StringComparison.Ordinal);
    }

    // ---- one thing ----

    [Fact]
    public void In_the_pits_he_brings_one_thing_with_its_clicks_and_what_it_is_good_for()
    {
        var stage = Asked();
        Say(stage, "It pushes.", "test.when");
        Say(stage, "After.", "lead.come-in");
        var from = stage.Line.Heard.Count;
        stage.ComeIn();
        Hear(stage, "lead.why", from);
        Assert.Equal(["lead.try", "lead.why"], stage.Said.Skip(from));
        Assert.Equal("Try this: take off some rear wing, one click.", Text(stage, "lead.try"));
        Assert.Equal("That's for more grip at the front. The rest of it is on your screen. Two laps, then tell me.", Text(stage, "lead.why"));
        Assert.Equal((TestPhase.Load, 2, true), (Test(stage).Phase, Test(stage).LapsWanted, Test(stage).IsByFeel));
        // One thing, and nothing about any evening.
        Assert.Equal(["Rear wing"], stage.Desk.Card.Steps.Take(1).Select(step => step.Text));
        DoTheList(stage);
        Assert.Equal("lead.on", stage.Said.Last());
        from = stage.Line.Heard.Count;
        stage.GoOut();
        Hear(stage, "lead.how", from, 900);
        // The lap out of the pits and two more.
        Assert.InRange(stage.Laps.Count, 5, 7);
        Say(stage, "Better.", "lead.better");
        from = stage.Line.Heard.Count;
        Say(stage, "It's fine now.", "lead.copy");
        stage.ComeIn();
        Hear(stage, "lead.done", from);
        Assert.Equal("Good, we leave it like that. Save it under a new name.", Text(stage, "lead.done"));
        Assert.Equal("6 degrees", stage.Values[Wing]);
        Assert.Empty(stage.Desk.Card.Steps);
        // He is content, and stays so.
        stage.GoOut();
        stage.Live(900);
        Assert.Equal("lead.done", stage.Said.Last(call => call.StartsWith("lead.", StringComparison.Ordinal)));
    }

    /// <summary>What is not better comes off with the next change, on one list.</summary>
    [Theory]
    [InlineData("Worse.")]
    [InlineData("Feels the same.")]
    [InlineData("I can't tell.")]
    public void What_is_no_better_comes_off_again_and_the_next_thing_follows(string said)
    {
        var stage = AtFirstRun();
        Say(stage, said, "lead.off");
        var from = stage.Line.Heard.Count;
        stage.ComeIn();
        Hear(stage, "lead.why", from);
        // He has heard on the track that it comes off.
        Assert.Equal(["lead.try", "lead.why"], stage.Said.Skip(from));
        Assert.DoesNotContain("wing", Text(stage, "lead.try"), StringComparison.Ordinal);
        // One new thing stands on the list, and below it what goes back. He says so.
        Assert.Equal(["Rear ride height", "Rear wing"], stage.Desk.Card.Steps.Take(2).Select(step => step.Text));
        Assert.Contains("The one before goes back", Text(stage, "lead.why"), StringComparison.Ordinal);
        Assert.Contains(stage.Desk.Card.Steps, step => step is { Text: "Rear wing", To: "7 degrees" });
        DoTheList(stage);
        Assert.Equal("7 degrees", stage.Values[Wing]);
        Assert.Equal((TestPhase.Drive, 3), (Test(stage).Phase, Test(stage).Run));
    }

    /// <summary>What he says to "better, the same or worse?", and what becomes of the change.</summary>
    [Theory]
    [InlineData("en", "Great.", "lead.better")]
    [InlineData("en", "It doesn't push any more.", "lead.better")]
    [InlineData("en", "Better, but it still pushes a bit.", "lead.better")]
    [InlineData("en", "Keep it.", "lead.better")]
    [InlineData("en", "It's good now.", "lead.copy")]
    [InlineData("en", "It still pushes.", "lead.off")]
    [InlineData("en", "Now the rear steps out.", "lead.off")]
    [InlineData("en", "Take it off.", "lead.off")]
    // An order about what is on the car, not a word about the one before.
    [InlineData("en", "Worse, take it off.", "lead.off")]
    [InlineData("en", "It's worse, go back to the old one.", "lead.off")]
    [InlineData("en", "The old one was worse.", "lead.better")]
    [InlineData("en", "The other one was better.", "lead.off")]
    [InlineData("pt-BR", "O outro estava melhor.", "lead.off")]
    [InlineData("es-ES", "La otra era mejor.", "lead.off")]
    [InlineData("en", "Much better than before.", "lead.better")]
    [InlineData("en", "It was much better before.", "lead.off")]
    [InlineData("pt-BR", "Bem melhor que antes.", "lead.better")]
    [InlineData("es-ES", "Mucho mejor que antes.", "lead.better")]
    [InlineData("en", "Don't take it off, it's better.", "lead.better")]
    [InlineData("pt-BR", "Ficou pior, tira isso.", "lead.off")]
    [InlineData("pt-PT", "Pior, volta atrás.", "lead.off")]
    [InlineData("es-ES", "Va peor, quítalo.", "lead.off")]
    [InlineData("es-419", "Peor, sácalo.", "lead.off")]
    // Here "volta" is a lap.
    [InlineData("pt-BR", "Melhorou na última volta.", "lead.better")]
    [InlineData("pt-PT", "Melhor nesta volta.", "lead.better")]
    [InlineData("en", "That helped.", "lead.better")]
    [InlineData("en", "Didn't help.", "lead.off")]
    [InlineData("pt-BR", "Ajudou.", "lead.better")]
    [InlineData("pt-BR", "Não ajudou.", "lead.off")]
    [InlineData("es-ES", "No ha servido.", "lead.off")]
    [InlineData("en", "I didn't feel anything.", "lead.off")]
    [InlineData("pt-BR", "Ainda sai um pouco de frente.", "lead.off")]
    [InlineData("pt-BR", "Agora tá bom.", "lead.copy")]
    [InlineData("pt-PT", "Está melhor.", "lead.better")]
    [InlineData("es-ES", "Sigue subvirando.", "lead.off")]
    [InlineData("es-419", "Quedó peor.", "lead.off")]
    [InlineData("en", "Better, but now the rear steps out on entry.", "lead.come-in")]
    [InlineData("en", "Better on entry, worse on exit.", "test.overall")]
    [InlineData("en", "One more lap.", "radio.copy")]
    [InlineData("en", "I'll tell you later.", "radio.copy")]
    public void How_it_feels_now_can_be_said_in_many_ways(string language, string said, string answer)
    {
        var stage = AtFirstRun(language);
        var at = stage.Now;
        Say(stage, said, answer);
        // He has just spoken: an answer does not wait for the next straight. The longest of these sentences takes him three seconds.
        Assert.InRange(stage.Line.Heard.Last(heard => heard.Call.Name == answer).From - at, 0, 6.5);
        var isDecided = answer is "lead.off" or "lead.copy" or "lead.come-in";
        Assert.Equal(!isDecided, stage.Lab.ForAi().Test?.Phase is TestPhase.Ask or TestPhase.Choose);
    }

    /// <summary>What he says to "shall we try one more thing?": one more, enough, or this one comes off after all.</summary>
    [Theory]
    [InlineData("en", "Yes.", 3)]
    [InlineData("en", "Good, one more.", 3)]
    [InlineData("en", "Not bad, one more.", 3)]
    [InlineData("en", "It still pushes a bit.", 3)]
    [InlineData("pt-BR", "Boa, mais uma.", 3)]
    [InlineData("es-ES", "Bien, una más.", 3)]
    [InlineData("es-ES", "Otra más.", 3)]
    [InlineData("es-419", "Dale.", 3)]
    [InlineData("en", "A bit more.", 3)]
    [InlineData("pt-BR", "Mais um pouco.", 3)]
    [InlineData("es-ES", "Sí, un paso más.", 3)]
    [InlineData("pt-PT", "Força.", 3)]
    [InlineData("en", "No, that's fine.", 0)]
    [InlineData("en", "I don't want to try another one.", 0)]
    [InlineData("en", "Leave it like that.", 0)]
    [InlineData("en", "It's fine now.", 0)]
    [InlineData("en", "Not really.", 0)]
    [InlineData("es-419", "Ya estuvo.", 0)]
    [InlineData("pt-PT", "Não, está bom assim.", 0)]
    [InlineData("es-ES", "No quiero probar más.", 0)]
    [InlineData("en", "No, take it off.", -3)]
    public void One_more_or_enough_can_be_said_in_many_ways(string language, string said, int run)
    {
        var stage = AtFirstRun(language);
        Say(stage, language[..2] switch { "pt" => "Melhor.", "es" => "Mejor.", _ => "Better." }, "lead.better");
        Say(stage, said, run < 0 ? "lead.off" : "lead.copy");
        Assert.Equal((run == 0 ? TestPhase.Done : TestPhase.Load, Math.Max(2, Math.Abs(run)), run < 0), (Test(stage).Phase, Test(stage).Run, Test(stage).Kept is { Count: 0 }));
    }

    /// <summary>What has helped goes one step further first, and he says so. Whoever wants something else instead keeps it and gets another thing.</summary>
    [Theory]
    [InlineData("en", "Something else.")]
    [InlineData("en", "No, something else.")]
    [InlineData("en", "No more of that.")]
    [InlineData("pt-BR", "Mais disso não.")]
    [InlineData("es-ES", "No más de eso.")]
    [InlineData("en", "Let's try something different.")]
    [InlineData("pt-BR", "Outra coisa.")]
    [InlineData("pt-PT", "Não, outra coisa.")]
    [InlineData("es-ES", "Otra cosa.")]
    [InlineData("es-419", "Mejor algo diferente.")]
    public void Who_wants_something_else_does_not_get_the_same_once_more(string language, string said)
    {
        var stage = AtFirstRun(language);
        Say(stage, language[..2] switch { "pt" => "Melhor.", "es" => "Mejor.", _ => "Better." }, "lead.better");
        Assert.Matches("something else|outra coisa|otra cosa", Text(stage, "lead.better"));
        Say(stage, said, "lead.copy");
        Assert.Equal((TestPhase.Load, false, "rear-ride-height", "rear-wing"), (Test(stage).Phase, Test(stage).IsFurther, Test(stage).ToDo![0].SettingId, Test(stage).Kept![0].SettingId));
        // Nor this one, when he does not want it either.
        var from = stage.Line.Heard.Count;
        stage.ComeIn();
        Hear(stage, "lead.why", from);
        Say(stage, said, "lead.why");
        Assert.DoesNotContain(Test(stage).ToDo!, change => change.SettingId is "rear-ride-height" or "rear-wing");
    }

    /// <summary>"OK" and "I'm coming in" only say that he has heard it. Nothing is dropped, and nobody tells him that the list is still open.</summary>
    [Fact]
    public void Whoever_only_says_that_he_has_heard_it_loses_nothing()
    {
        var stage = AtFirstRun();
        Say(stage, "The same.", "lead.off");
        Say(stage, "OK, I'm coming in.", "radio.copy");
        stage.ComeIn();
        Hear(stage, "lead.why");
        foreach (var said in new[] { "OK.", "Good.", "Got it." })
        {
            stage.Tell(said);
            stage.Live(10);
        }
        stage.Press(CommandKind.Confirm);
        stage.Live(10);
        Assert.Equal((TestPhase.Load, 3), (Test(stage).Phase, Test(stage).Run));
        Assert.DoesNotContain("test.still-open", stage.Said);
        // But who says that it is done, and it is not, hears what is missing.
        Say(stage, "It's done.", "test.still-open");
        DoTheList(stage);
        // He says it once more, although the game has shown it: he does not want to skip the laps.
        Say(stage, "It's done.", "lead.on");
        stage.Tell("Good.");
        stage.Live(10);
        Assert.Equal((TestPhase.Drive, 3), (Test(stage).Phase, Test(stage).Run));
    }

    /// <summary>He was asked on the track whether he wants one more, and had his hands full.</summary>
    [Fact]
    public void Who_does_not_say_whether_he_wants_one_more_is_asked_again_when_he_is_in()
    {
        var stage = AtFirstRun();
        Say(stage, "Better.", "lead.better");
        stage.Live(100);
        var from = stage.Line.Heard.Count;
        stage.ComeIn();
        Hear(stage, "lead.better", from);
        stage.Live(120);
        // Beside the time of the lap on which he came in.
        Assert.Single(stage.Said.Skip(from), call => call != "lap.time");
        Say(stage, "Yes.", "lead.why");
    }

    /// <summary>Whoever does not want to talk drives on. Nobody keeps his times back for the rest of the evening, and nobody asks a third time.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_drives_off_without_an_answer_keeps_the_car_as_it_is(bool isJudged)
    {
        var stage = AtFirstRun();
        if (isJudged) Say(stage, "Better.", "lead.better");
        Assert.Equal(!isJudged, stage.Desk.KeepsTimesBack);
        stage.Live(150);
        Assert.False(stage.Desk.KeepsTimesBack);
        // A lonely word is for something else by now.
        Assert.False(stage.Tell("No."));
        Assert.Equal(isJudged ? TestPhase.Choose : TestPhase.Ask, Test(stage).Phase);
        stage.ComeIn();
        Hear(stage, isJudged ? "lead.better" : "lead.how", stage.Line.Heard.Count);
        stage.Live(30);
        var from = stage.Line.Heard.Count;
        stage.GoOut();
        stage.Live(600);
        Assert.Equal("6 degrees", stage.Values[Wing]);
        Assert.True(stage.Lab.ForAi().Test is null or { Phase: TestPhase.Done });
        stage.ComeIn();
        stage.Live(30);
        Assert.DoesNotContain(stage.Said.Skip(from), call => call is "lead.how" or "lead.better" or "lead.try" or "lead.ask");
        // What he has called better has to be saved under a name.
        Assert.Equal(isJudged, stage.Said.Skip(from).Contains("lead.done"));
    }

    /// <summary>What he did not like today nobody brings again, also when he complains again an hour later.</summary>
    [Fact]
    public void What_he_did_not_like_is_not_brought_again_in_this_session()
    {
        var stage = AtFirstRun();
        Say(stage, "Worse.", "lead.off");
        stage.ComeIn();
        Hear(stage, "lead.why", stage.Line.Heard.Count);
        Assert.Contains("rear ride height", Text(stage, "lead.try"), StringComparison.Ordinal);
        Say(stage, "No, not that one.", "lead.why");
        Say(stage, "Not now.", "lead.done");
        stage.Live(600);
        var from = stage.Line.Heard.Count;
        Say(stage, "It pushes on exit.", "lead.why");
        var again = stage.Line.Heard.Skip(from).Single(heard => heard.Call.Name == "lead.try").Text;
        Assert.DoesNotContain("wing", again, StringComparison.Ordinal);
        Assert.DoesNotContain("rear ride height", again, StringComparison.Ordinal);
        // In the next session the car, the track and the driver are others.
        Say(stage, "Not now.", "lead.done");
        stage.NextSession(SessionKind.Practice);
        stage.Live(10);
        Say(stage, "It pushes on exit.", "lead.why");
        Assert.Contains("rear wing", Text(stage, "lead.try"), StringComparison.Ordinal);
    }

    /// <summary>They were through with it, but on the next run he wants to go on. He does not have to say again what bothers him.</summary>
    [Fact]
    public void One_more_is_enough_to_go_on_after_the_end()
    {
        var stage = AtFirstRun();
        Say(stage, "It's good now.", "lead.copy");
        stage.ComeIn();
        Hear(stage, "lead.done");
        stage.Live(200);
        Say(stage, "One more.", "lead.why");
        Assert.Equal((Feeling.Understeer, TestPhase.Load), (Test(stage).Complaint, Test(stage).Phase));
    }

    /// <summary>On the way out of the car's first run with the change, and he has been asked how it is.</summary>
    private static GarageStage AtFirstRun(string language = "en")
    {
        var stage = Asked(language);
        Say(stage, language switch { "pt-BR" => "Sai de frente na saída.", "pt-PT" => "Foge de frente à saída.", "es-ES" => "Se va de morro a la salida.", "es-419" => "Se va de trompa a la salida.", _ => "It pushes on exit." }, "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        DoTheList(stage);
        var from = stage.Line.Heard.Count;
        stage.GoOut();
        Hear(stage, "lead.how", from, 900);
        return stage;
    }

    [Fact]
    public void Who_comes_in_before_he_was_asked_is_asked_in_the_garage()
    {
        var stage = Asked();
        Say(stage, "It pushes on exit.", "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        DoTheList(stage);
        var from = stage.Line.Heard.Count;
        stage.GoOut();
        stage.Live(280);
        stage.ComeIn();
        Hear(stage, "lead.how", from);
        Say(stage, "Better.", "lead.better");
        Say(stage, "Yes.", "lead.why");
        Assert.Equal(3, Test(stage).Run);
    }

    /// <summary>He says it himself, on the track or in the garage: then nobody has to ask.</summary>
    [Fact]
    public void Who_complains_by_himself_gets_one_thing_without_another_question()
    {
        var stage = Garage();
        stage.IsOwn();
        stage.GoOut();
        stage.Live(150);
        Say(stage, "It's pushing on exit.", "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        Assert.DoesNotContain(stage.Said, call => call is "lead.ask" or "setup.heard" or "setup.time" or "setup.origin");
        // Whoever names a time wants a real test.
        stage = Garage();
        stage.IsOwn();
        stage.Live(5);
        Say(stage, "I have 45 minutes and it pushes on exit.", "setup.offer");
    }

    /// <summary>One thing by feel, and now he has an evening for it: that is a real test, with a base run and a proof.</summary>
    [Fact]
    public void Who_names_a_time_in_the_middle_of_it_gets_a_real_test()
    {
        var stage = Asked();
        Say(stage, "It pushes on exit.", "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        Say(stage, "I want to test the setup, I have 45 minutes.", "setup.complaint");
        Say(stage, "It pushes on exit.", "setup.offer");
        Say(stage, "Yes.", "test.first-run");
        Assert.Equal((TestPhase.Drive, 1, false), (Test(stage).Phase, Test(stage).Run, Test(stage).IsByFeel));
    }

    /// <summary>He was asked on the track and has said nothing. In the garage he wants a real test: then nobody asks once more, not even between his yes and the first run.</summary>
    [Fact]
    public void Who_plans_a_test_is_not_asked_how_the_car_feels()
    {
        var stage = Asked();
        stage.Live(200);
        stage.ComeIn();
        var from = stage.Line.Heard.Count;
        Assert.True(stage.Tell("Let's test the setup, I have 45 minutes and it pushes on exit."));
        Hear(stage, "setup.offer", from);
        Say(stage, "Yes.", "test.first-run");
        Assert.DoesNotContain("lead.ask", stage.Said.Skip(from));
    }

    [Fact]
    public void What_should_I_change_says_it_once_more()
    {
        var stage = Asked();
        Say(stage, "It pushes on exit.", "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        Say(stage, "What should I change?", "lead.why");
        Assert.Contains("take off some rear wing", Text(stage, "lead.try"), StringComparison.Ordinal);
        // Nor does whoever asks whether there is more to do refuse this one.
        stage.Tell("Something else?");
        stage.Live(5);
        Assert.Equal((TestPhase.Load, "rear-wing"), (Test(stage).Phase, Test(stage).ToDo![0].SettingId));
    }

    [Fact]
    public void Something_else_that_bothers_him_begins_a_new_list_and_what_he_likes_stays()
    {
        var stage = AtFirstRun();
        Say(stage, "Better.", "lead.better");
        Say(stage, "The rear is loose on entry now.", "lead.come-in");
        var from = stage.Line.Heard.Count;
        stage.ComeIn();
        Hear(stage, "lead.why", from);
        Assert.Equal((Feeling.Oversteer, 2), (Test(stage).Complaint, Test(stage).Run));
        Assert.Contains("a calmer rear", Text(stage, "lead.why"), StringComparison.Ordinal);
        Assert.DoesNotContain(stage.Desk.Card.Steps, step => step.Text == "Rear wing" && step.To == "7 degrees");
    }

    [Fact]
    public void Three_things_that_do_not_help_are_enough()
    {
        var stage = Garage(truth: static _ => new CarTruth(0, 0.6f, Where: FeelingPhase.Exit));
        var driver = new GarageDriver(stage) { Tests = false, Wrong = 0 }.Evening(90);
        Assert.Contains("it's not the car", Text(stage, "lead.done"), StringComparison.Ordinal);
        Assert.Equal(3, driver.Calls.Count(call => call == "lead.try"));
        Assert.Equal(GarageSetups.Gt3()[Wing], stage.Values[Wing]);
        Assert.Equal(GarageSetups.Gt3()[Bar], stage.Values[Bar]);
    }

    /// <summary>"None of it helped, so it's not the car. Take it off again" would be wrong when one thing has helped, and only the step after it and all others have not.</summary>
    [Fact]
    public void Who_has_found_something_that_helps_does_not_hear_that_nothing_did()
    {
        var stage = AtFirstRun();
        Say(stage, "Better.", "lead.better");
        Say(stage, "One more.", "lead.copy");
        while (Test(stage).Phase != TestPhase.Done)
        {
            Run("lead.why");
            var from = stage.Line.Heard.Count;
            stage.GoOut();
            Hear(stage, "lead.how", from, 900);
            Say(stage, "Feels the same.", "lead.off");
            Assert.InRange(Test(stage).Run, 1, 9);
        }
        Run("lead.done");
        Assert.Matches("(?i)this one (comes )?off again", Text(stage, "lead.done"));
        Assert.Equal("6 degrees", stage.Values[Wing]);

        void Run(string call)
        {
            var from = stage.Line.Heard.Count;
            stage.ComeIn();
            Hear(stage, call, from);
            DoTheList(stage);
        }
    }

    /// <summary>The first time he may have forgotten it. Whoever goes out without it again does not want it.</summary>
    [Fact]
    public void Who_leaves_it_alone_twice_is_left_alone()
    {
        var stage = Asked();
        Say(stage, "It pushes on exit.", "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        stage.GoOut();
        Hear(stage, "lead.still", within: 120);
        // Nobody keeps his times back meanwhile: he drives as always.
        Assert.False(stage.Desk.KeepsTimesBack);
        stage.Live(200);
        var from = stage.Line.Heard.Count;
        stage.ComeIn();
        Hear(stage, "lead.why", from);
        stage.GoOut();
        stage.Live(400);
        Assert.Null(stage.Lab.ForAi().Test);
        stage.ComeIn();
        stage.Live(60);
        Assert.Equal(2, stage.Said.Count(call => call == "lead.try"));
        Assert.Single(stage.Said, call => call == "lead.still");
        // But he comes when he is called.
        Say(stage, "It pushes on exit.", "lead.why");
    }

    [Theory]
    [InlineData("No, not the wing.", "lead.why")]
    [InlineData("Skip this one.", "lead.why")]
    [InlineData("Let's try something else.", "lead.why")]
    [InlineData("Not now.", "lead.done")]
    [InlineData("Leave the car as it is.", "lead.done")]
    public void He_can_refuse_one_thing_or_all_of_it(string said, string answer)
    {
        var stage = Asked();
        Say(stage, "It pushes on exit.", "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        var from = stage.Line.Heard.Count;
        Say(stage, said, answer);
        if (answer == "lead.done") Assert.Equal("Then we leave the car as it is.", Text(stage, answer));
        else Assert.DoesNotContain("wing", stage.Line.Heard.Skip(from).Single(heard => heard.Call.Name == "lead.try").Text, StringComparison.Ordinal);
    }

    /// <summary>He may stay in the car: standing in his box is as good as the garage.</summary>
    [Fact]
    public void He_brings_it_as_soon_as_the_car_stands_in_its_box()
    {
        var stage = Asked();
        Say(stage, "It pushes on exit.", "lead.come-in");
        stage.Dials = static player => player.Driving = true;
        stage.ComeIn();
        Hear(stage, "lead.why");
    }

    [Fact]
    public void What_goes_by_feel_ends_with_the_session()
    {
        var stage = Asked();
        Say(stage, "It pushes on exit.", "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        var from = stage.Line.Heard.Count;
        stage.NextSession(SessionKind.Practice);
        stage.Live(60);
        Assert.Null(stage.Lab.ForAi().Test);
        Assert.DoesNotContain(stage.Said.Skip(from), call => call.StartsWith("lead.", StringComparison.Ordinal));
    }

    // ---- times ----

    /// <summary>For the two laps he feels first. But it is no test: when he asks he gets his time, and his overlays show it as always.</summary>
    [Fact]
    public void While_something_is_on_trial_he_tells_no_times_by_himself()
    {
        var stage = Asked();
        Say(stage, "It pushes on exit.", "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        DoTheList(stage);
        stage.GoOut();
        stage.Live(300);
        Assert.Equal((TestPhase.Drive, true, false, false), (Test(stage).Phase, stage.Desk.KeepsTimesBack, stage.Desk.FeelsFirst, stage.Race.FeelsFirst));
        Say(stage, "What was my last lap?", "answer.last-lap");
    }

    // ---- a setup that may not leave this PC ----

    /// <summary>
    /// Bought, or nobody has said whose it is: he names the change all the same, or he would be of no use to whoever drives bought setups. But only on a sheet that stays
    /// here, which means Windows' own voice, and no brain ever gets to know it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Of_a_bought_or_unknown_setup_he_names_the_change_on_this_PC_and_nowhere_else(bool isTold)
    {
        var stage = Garage();
        if (isTold) stage.Lab.SetupIsFrom(SetupOrigin.Bought);
        stage.Live(2);
        stage.GoOut();
        Hear(stage, "lead.ask", within: 900);
        Say(stage, "It pushes on exit.", "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        var spoken = stage.Line.Heard.Where(heard => heard.Text.Contains("wing", StringComparison.Ordinal)).ToList();
        Assert.Equal("Try this: take off some rear wing, one click.", Assert.Single(spoken).Text);
        Assert.All(stage.Line.Heard.Where(heard => heard.Call.Name is "lead.try" or "lead.why"), heard => Assert.True(heard.Call.Facts.StaysHere));
        Assert.Equal("{}", spoken[0].Call.Facts.ToJson());
        // Nobody has asked him whose setup it is.
        Assert.DoesNotContain("setup.origin", stage.Said);
        var picture = stage.Desk.Knows.Picture(stage.Race, new PictureRules(new Units(true, true), Names: false, BoughtSetups: false, stage.Lab.Shelf)).ToJson();
        Assert.Contains("restricted", picture, StringComparison.Ordinal);
        Assert.DoesNotContain("wing", picture, StringComparison.OrdinalIgnoreCase);
        // And never a value of it: that stands on the card and nowhere else.
        Say(stage, "No, not that one.", "lead.why");
        Assert.Contains("rear ride height", Text(stage, "lead.try"), StringComparison.Ordinal);
        Assert.Contains("your screen", Text(stage, "lead.try"), StringComparison.Ordinal);
        Assert.Contains(stage.Desk.Card.Steps, step => step is { Text: "Rear ride height", From: "66.0 mm" });
        Assert.DoesNotContain(stage.Line.Heard.Last(heard => heard.Call.Name == "lead.try").Call.Facts.Facts, fact => fact.Path is "test.from" or "test.to" or "test.about" or "test.shows");
    }

    /// <summary>In the garage of a prototype nobody can turn a ride height, it only shows it. So he names the screw, and of a setup that nobody may know no number.</summary>
    [Theory]
    [InlineData(true, "with the rear pushrod, until ")]
    [InlineData(false, "with the rear pushrod")]
    public void A_height_that_the_garage_only_shows_is_named_with_the_screw_for_it(bool isOwn, string how)
    {
        var stage = new GarageStage(GarageSetups.Prototype(), Sim.IRacing, SessionKind.Practice, static settings => settings.Engineer.Language = "en", car: "cadillacvseriesrgtp", cars: new CarLibrary()) { Truth = static _ => new CarTruth(0, 0.6f, Where: FeelingPhase.Middle) };
        if (isOwn) stage.IsOwn();
        stage.GoOut();
        Hear(stage, "lead.ask", within: 900);
        Say(stage, "It pushes in the middle of the corner.", "lead.come-in");
        stage.ComeIn();
        Hear(stage, "lead.why");
        for (var tries = 0; tries < 2 && !Text(stage, "lead.try").Contains("rear ride height", StringComparison.Ordinal); tries++) Say(stage, "Not that one.", "lead.why");
        Assert.Contains("raise the rear ride height " + how, Text(stage, "lead.try"), StringComparison.Ordinal);
        Assert.Equal(isOwn, Text(stage, "lead.try").Contains("fifty-one point eight", StringComparison.Ordinal));
        Assert.Contains(stage.Desk.Card.Steps, step => step is { Text: "Rear pushrod, until the ride height shows", To: "51.8 mm" });
    }

    /// <summary>What he says stands in the garage of that car: a third spring is no heave spring there, and dive planes are not raised.</summary>
    [Theory]
    [InlineData("en", "Rear third spring", "rear-heave-spring", 1, "stiffer", "stiffen the rear third spring")]
    [InlineData("en", "Rear heave spring", "rear-heave-spring", 1, "stiffer", "stiffen the rear heave spring")]
    [InlineData("en", "Front third spring", "front-heave-spring", -1, "softer", "soften the front third spring")]
    [InlineData("en", "Dive planes", "dive-planes", 1, "1 step more wing", "put on more dive plane")]
    [InlineData("en", "Dive planes", "dive-planes", -1, "1 step less wing", "take off some dive plane")]
    [InlineData("pt-BR", "Dive planes", "dive-planes", 1, "1 step more wing", "colocar mais canard na frente")]
    [InlineData("es-ES", "Front third spring", "front-heave-spring", -1, "softer", "ablandar el tercer muelle delantero")]
    public void What_he_names_is_called_like_that_in_the_garage(string language, string name, string id, int steps, string words, string said)
    {
        var change = new SettingChange("", name, id, "", "", steps, IsReading: false) { Words = words };
        var phrases = new Phrases(Languages.Parse(language), Wsr.Core.Settings.Character.CalmPro, new SpeakingTime(Languages.Parse(language)));
        Assert.Contains(said, phrases.Say("lead.try", Wsr.Engineer.Garage.GarageFacts.Change(new FactSheet(new(true, true), true).Block("test"), "change", change))!.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void His_own_setup_may_be_spoken_of_by_any_voice()
    {
        var stage = AtFirstRun();
        Assert.All(stage.Line.Heard, heard => Assert.False(heard.Call.Facts.StaysHere));
    }

    // ---- a fixed setup ----

    [Theory]
    // [InlineData("en", 0, "We have the brake bias, the traction control and the ABS.")]  // 261227-120102 CLA
    // removed  261227-120102 CLA
    // [InlineData("en", 1, "All we have is the brake bias.")]  // 261227-120102 CLA
    [InlineData("en", 0, "All we have is the brake bias.")]  // 261227-120102 CLA
    // [InlineData("pt-BR", 0, "Temos o balanço de freio, o controle de tração e o ABS.")]  // 261227-120102 CLA
    [InlineData("pt-BR", 0, "Só temos o balanço de freio.")]  // 261227-120102 CLA
    // [InlineData("es-ES", 0, "Tenemos el reparto de frenada, el control de tracción y el ABS.")]  // 261227-120102 CLA
    [InlineData("es-ES", 0, "Solo tenemos el reparto de frenada.")]  // 261227-120102 CLA
    // [InlineData("en", 2, "nothing to turn in the cockpit")]  // 261227-120102 CLA
    [InlineData("en", 1, "nothing to turn in the cockpit")]  // 261227-120102 CLA
    // public void With_a_fixed_setup_he_says_once_what_this_car_has_in_the_cockpit(string language, int car, string said)  // 261227-120102 CLA
    public void With_a_fixed_setup_he_says_once_that_there_is_only_the_brake_bias(string language, int car, string said)  // 261227-120102 CLA
    {
        var stage = Garage(language, isFixed: true);
        stage.Dials = player =>
        {
            Array.Fill(player.Controls, float.NaN);
            // if (car < 2) player.Controls[(int)InCarControl.BrakeBias] = 52.5f;  // 261227-120102 CLA
            if (car == 0) player.Controls[(int)InCarControl.BrakeBias] = 52.5f;  // 261227-120102 CLA
            // The game shows them, and the series does not let him touch them.
            // if (car == 0) (player.Controls[(int)InCarControl.TractionControl], player.Controls[(int)InCarControl.Abs]) = (4, 5);  // 261227-120102 CLA
            (player.Controls[(int)InCarControl.TractionControl], player.Controls[(int)InCarControl.Abs]) = (4, 5);  // 261227-120102 CLA
            // He sits in the car and waits a moment before he drives off.
            if (!stage.Drives) player.Driving = true;
        };
        Hear(stage, "fixed.today", within: 60);
        Assert.Contains(said, Text(stage, "fixed.today"), StringComparison.Ordinal);
        stage.GoOut();
        stage.Live(900);
        // Where nothing can be turned either, nobody asks how it feels.
        // Assert.Equal(car == 2 ? 0 : 1, stage.Said.Count(call => call == "lead.ask"));  // 261227-120102 CLA
        Assert.Equal(car == 1 ? 0 : 1, stage.Said.Count(call => call == "lead.ask"));  // 261227-120102 CLA
        stage.NextSession(SessionKind.Qualifying);
        stage.Live(60);
        stage.NextSession(SessionKind.Race);
        stage.GoOut();
        stage.Live(200);
        Assert.Single(stage.Said, call => call == "fixed.today");
    }

    /// <summary>A car with a fixed setup, and what stands on its dials. He has heard the question how it feels.</summary>
    private static (GarageStage Stage, Dictionary<InCarControl, float> Dials) AskedWithFixedSetup(string language = "en", bool hears = true)
    {
        var dials = new Dictionary<InCarControl, float> { [InCarControl.BrakeBias] = 52.5f, [InCarControl.TractionControl] = 4 };
        var stage = Garage(language, isFixed: true, hears: hears);
        stage.Dials = player =>
        {
            foreach (var (dial, value) in dials) player.Controls[(int)dial] = value;
        };
        stage.GoOut();
        Hear(stage, "lead.ask", within: 900);
        return (stage, dials);
    }

    /// <summary>"Zero help on the setup": most series are fixed, and there the brake bias is what he can lead with, never TC or ABS. He begins, and he says it on the track, where they are turned.</summary>
    [Fact]
    // public void With_a_fixed_setup_he_leads_from_dial_to_dial()  // 261227-120102 CLA
    public void With_a_fixed_setup_he_leads_with_the_brake_bias_alone()  // 261227-120102 CLA
    {
        var (stage, dials) = AskedWithFixedSetup();
        Say(stage, "The rear is loose.", "test.when");
        Say(stage, "I can't tell.", "lead.why");
        Assert.Matches("(?i)move the brake bias forward[,.] from fifty-two point five to fifty-three point five[.]$", Text(stage, "lead.try"));
        Assert.Equal("That's for a calmer rear. Two laps, then tell me.", Text(stage, "lead.why"));
        // Open, and no warning: that is for a setting that the game shows otherwise.
        Assert.Equal([new CardStep("Brake bias", "52.5", "53.5", null)], stage.Desk.Card.Steps);
        dials[InCarControl.BrakeBias] = 53.5f;
        var (from, laps) = (stage.Line.Heard.Count, stage.Laps.Count);
        Hear(stage, "lead.how", from, 400);
        Assert.InRange(stage.Laps.Count - laps, 2, 3);
        Assert.True(stage.Desk.Card.Steps[0].Done);
        Say(stage, "Better.", "lead.better");
        Say(stage, "One more.", "lead.why");
        // It has helped, so first more of the same. That was one too many, and only that goes back.
        Assert.Contains("lead.further", stage.Said);
        Assert.Matches("(?i)move the brake bias forward.*fifty-three point five.*fifty-four point five", Text(stage, "lead.try"));
        dials[InCarControl.BrakeBias] = 54.5f;
        Hear(stage, "lead.how", stage.Line.Heard.Count, 400);
        // Say(stage, "Worse.", "lead.why");  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // Assert.Contains("fifty-three point five", Text(stage, "lead.off"), StringComparison.Ordinal);  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // Assert.Matches("(?i)increase the traction control.*four.*five", Text(stage, "lead.try"));  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // dials[InCarControl.BrakeBias] = 53.5f;  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // dials[InCarControl.TractionControl] = 5;  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // Hear(stage, "lead.how", stage.Line.Heard.Count, 400);  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // There is no second dial, and he does not say that it is not the car.
        Say(stage, "Worse.", "lead.dials-done");
        // Assert.StartsWith("Turn that back to four. That's all the cockpit can do", Text(stage, "lead.dials-done"), StringComparison.Ordinal);  // 261227-120102 CLA
        Assert.Matches("(?i)back to fifty-three point five", Text(stage, "lead.dials-done"));  // 261227-120102 CLA
        // He may have his hands full now: both numbers stay on the card until it is turned.
        // Assert.Equal([new CardStep("Traction control", "5", "4", null)], stage.Desk.Card.Steps);  // 261227-120102 CLA
        Assert.Equal([new CardStep("Brake bias", "54.5", "53.5", null)], stage.Desk.Card.Steps);  // 261227-120102 CLA
        Assert.True(stage.Desk.Card.InCar);
        // dials[InCarControl.TractionControl] = 4;  // 261227-120102 CLA
        dials[InCarControl.BrakeBias] = 53.5f;  // 261227-120102 CLA
        stage.Live(1);
        Assert.Empty(stage.Desk.Card.Steps);
        from = stage.Line.Heard.Count;
        stage.Live(900);
        stage.ComeIn();
        stage.Live(60);
        Assert.DoesNotContain(stage.Said.Skip(from), call => call.StartsWith("lead.", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Said, call => call.StartsWith("setup.", StringComparison.Ordinal) || call is "lead.come-in" or "lead.done");
    }

    [Theory]
    // [InlineData("en", "The rear is loose on exit.", "increase the traction control")]  // 261227-120102 CLA
    [InlineData("en", "The rear is loose on entry.", "move the brake bias forward")]  // 261227-120102 CLA
    [InlineData("en", "It pushes on entry.", "move the brake bias rearward")]
    // [InlineData("en", "I have wheelspin on exit.", "increase the traction control")]  // 261227-120102 CLA
    // removed  261227-120102 CLA
    [InlineData("pt-BR", "A traseira escapa na entrada.", "levar o balanço de freio mais pra frente")]
    // [InlineData("pt-PT", "A traseira foge à saída.", "aumentar o controlo de tração")]  // 261227-120102 CLA
    // removed  261227-120102 CLA
    [InlineData("es-ES", "La trasera se va a la entrada.", "llevar el reparto de frenada más hacia delante")]
    [InlineData("es-419", "Se va de trompa en la entrada.", "llevar el balance de frenos más hacia atrás")]
    public void With_a_fixed_setup_what_he_says_himself_leads_to_the_dial_for_it(string language, string said, string change)
    {
        var (stage, _) = AskedWithFixedSetup(language);
        Say(stage, said, "lead.why");
        Assert.Contains(change, Text(stage, "lead.try"), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>TC would help, and the series does not allow it. Then he says that there is nothing to turn, and names no dial.</summary>
    [Theory]
    [InlineData("The rear is loose on exit.")]
    [InlineData("I have wheelspin on exit.")]
    public void With_a_fixed_setup_he_never_speaks_of_TC_or_ABS(string said)
    {
        var (stage, _) = AskedWithFixedSetup();
        Say(stage, said, "feel.cockpit");
        Assert.DoesNotContain("lead.try", stage.Said);
        Assert.DoesNotContain(stage.Line.Heard, line => System.Text.RegularExpressions.Regex.IsMatch(line.Text, "(?i)traction control|\\bABS\\b"));
    }

    /// <summary>One dial helps against it and no other: then "something else" gets an answer, and not the same dial again.</summary>
    [Theory]
    [InlineData("en", "It pushes on entry.", "Better.", "Something else.")]
    [InlineData("pt-BR", "Sai de frente na entrada.", "Melhor.", "Não, outra coisa.")]
    [InlineData("es-ES", "Se va de morro a la entrada.", "Mejor.", "Otra cosa.")]
    public void With_a_fixed_setup_he_says_when_there_is_nothing_else(string language, string said, string better, string other)
    {
        var (stage, dials) = AskedWithFixedSetup(language);
        Say(stage, said, "lead.why");
        dials[InCarControl.BrakeBias] = 51.5f;
        Hear(stage, "lead.how", stage.Line.Heard.Count, 400);
        Say(stage, better, "lead.better");
        // He only offers what there is.
        Assert.DoesNotMatch("something else|outra coisa|otra cosa", Text(stage, "lead.better"));
        Say(stage, other, "lead.dials-done");
        Assert.DoesNotContain("lead.further", stage.Said);
        Assert.Empty(stage.Desk.Card.Steps);
    }

    /// <summary>He says no word more about it when the driver does not want it, when he does not touch the dial, and when no dial helps.</summary>
    [Theory]
    [InlineData("It pushes on entry.", "Not now.", "lead.fine")]
    [InlineData("It pushes on entry.", "Enough.", "lead.fine")]
    [InlineData("It pushes on entry.", "Be quiet.", "radio.quiet")]
    [InlineData("It pushes on entry.", "", "")]
    [InlineData("It bottoms on the straight.", "", "feel.cockpit")]
    public void With_a_fixed_setup_he_does_not_go_on_for_ever(string said, string then, string last)
    {
        var (stage, dials) = AskedWithFixedSetup();
        Say(stage, said, last == "feel.cockpit" ? last : "lead.why");
        if (then.Length > 0) Say(stage, then, last);
        var from = stage.Line.Heard.Count;
        stage.Live(600);
        stage.ComeIn();
        stage.Live(60);
        stage.GoOut();
        stage.Live(600);
        Assert.DoesNotContain(stage.Said.Skip(from), call => call.StartsWith("lead.", StringComparison.Ordinal) || call.StartsWith("test.", StringComparison.Ordinal));
        Assert.Empty(stage.Desk.Card.Steps);
        // When he comes back to it himself, it goes on.
        // Say(stage, "The rear is loose on exit.", "lead.why");  // 261227-120102 CLA
        Say(stage, "The rear is loose on entry.", "lead.why");  // 261227-120102 CLA
    }

    /// <summary>"Braking" is a place on the track too, but this is a wish and no answer to "before or after you touch the throttle?".</summary>
    [Fact]
    public void Who_wants_to_try_something_in_a_corner_meanwhile_gets_that()
    {
        var (stage, _) = AskedWithFixedSetup();
        Say(stage, "The rear is loose.", "test.when");
        Say(stage, "Let me try braking ten metres later in turn five.", "trial.start");
        // One thing at a time: with another brake bias meanwhile nobody would know what has helped.
        stage.Live(300);
        Assert.Contains("trial.now", stage.Said);
        Assert.DoesNotContain(stage.Said, call => call is "lead.try" or "feel.cockpit");
    }

    /// <summary>Two laps later nobody turns it back any more: he drives with it.</summary>
    [Fact]
    public void A_dial_that_nobody_turns_back_does_not_stay_on_the_card_for_ever()
    {
        var (stage, dials) = AskedWithFixedSetup();
        Say(stage, "It pushes on entry.", "lead.why");
        dials[InCarControl.BrakeBias] = 51.5f;
        Hear(stage, "lead.how", stage.Line.Heard.Count, 400);
        Say(stage, "Worse.", "lead.dials-done");
        stage.Live(100);
        Assert.Equal([new CardStep("Brake bias", "51.5", "52.5", null)], stage.Desk.Card.Steps);
        stage.Live(200);
        Assert.Empty(stage.Desk.Card.Steps);
    }

    /// <summary>Not every car shows its dials to other programs. "One step more help" on the card of what has to go back would send him the wrong way.</summary>
    [Fact]
    public void Without_a_number_from_the_game_the_card_says_which_way_and_as_it_was()
    {
        var (stage, dials) = AskedWithFixedSetup();
        // dials[InCarControl.TractionControl] = float.NaN;  // 261227-120102 CLA
        (dials[InCarControl.BrakeBias], dials[InCarControl.TractionControl]) = (float.NaN, float.NaN);  // 261227-120102 CLA
        stage.Live(1);
        // Say(stage, "The rear is loose on exit.", "lead.why");  // 261227-120102 CLA
        Say(stage, "It pushes on entry.", "lead.why");  // 261227-120102 CLA
        // Assert.Equal([("Traction control", "", "1 step more help")], stage.Desk.Card.Steps.Select(step => (step.Text, step.From, step.To)));  // 261227-120102 CLA
        Assert.Equal([("Brake bias", "", "4 steps more to the rear")], stage.Desk.Card.Steps.Select(step => (step.Text, step.From, step.To)));  // 261227-120102 CLA
        Hear(stage, "lead.how", stage.Line.Heard.Count, 400);
        Say(stage, "Worse.", "lead.dials-done");
        // Assert.Equal([new CardStep("Traction control", "", "as it was", null)], stage.Desk.Card.Steps);  // 261227-120102 CLA
        Assert.Equal([new CardStep("Brake bias", "", "as it was", null)], stage.Desk.Card.Steps);  // 261227-120102 CLA
    }

    [Fact]
    public void With_a_fixed_setup_the_four_buttons_are_enough()
    {
        var (stage, dials) = AskedWithFixedSetup(hears: false);
        Press(CommandKind.WorseThanBefore, "test.when");
        Press(CommandKind.NextTestStep, "lead.why");
        dials[InCarControl.BrakeBias] = 53.5f;
        Hear(stage, "lead.how", stage.Line.Heard.Count, 400);
        // Press(CommandKind.WorseThanBefore, "lead.why");  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // Assert.Equal(["lead.off", "lead.try", "lead.why"], stage.Said.TakeLast(3));  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // Assert.Equal([new CardStep("Traction control", "4", "5", null), new CardStep("Brake bias", "53.5", "52.5", null)], stage.Desk.Card.Steps);  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // (dials[InCarControl.BrakeBias], dials[InCarControl.TractionControl]) = (52.5f, 5);  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // Hear(stage, "lead.how", stage.Line.Heard.Count, 400);  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // One step more of the same is offered, and "it is fine now" ends it.
        Press(CommandKind.BetterThanBefore, "lead.better");
        Press(CommandKind.SameAsBefore, "lead.copy");
        Assert.Empty(stage.Desk.Card.Steps);

        void Press(CommandKind button, string answer)
        {
            var from = stage.Line.Heard.Count;
            stage.Press(button);
            Hear(stage, answer, from);
        }
    }

    // ---- whole evenings ----

    [Theory]
    [InlineData("en", true, Sim.IRacing)]
    [InlineData("en", false, Sim.IRacing)]
    [InlineData("pt-BR", true, Sim.IRacing)]
    [InlineData("pt-PT", true, Sim.LeMansUltimate)]
    [InlineData("es-ES", true, Sim.IRacing)]
    [InlineData("es-419", true, Sim.LeMansUltimate)]
    [InlineData("pt-BR", false, Sim.LeMansUltimate)]
    public void A_practice_that_he_leads_ends_with_a_better_car_with_words_or_buttons_alone(string language, bool speaks, Sim sim)
    {
        var stage = Garage(language, sim, hears: speaks);
        var driver = new GarageDriver(stage) { Tests = false, ByButtons = !speaks, Wrong = 0 }.Evening(90);
        Assert.Equal(["lead.ask", "test.when", "lead.come-in", "lead.try", "lead.why"], driver.Calls.Where(call => call.StartsWith("lead.", StringComparison.Ordinal) || call.StartsWith("test.", StringComparison.Ordinal)).Take(5));
        Assert.Equal("lead.done", driver.Calls.Last());
        Assert.True(GarageStage.NumberOf(stage.Values[Wing]) < 7, driver.Talk);
        Assert.True(Test(stage) is { Phase: TestPhase.Done, IsOnCar: true }, driver.Talk);
        // Nothing of a test evening: no time to name, nobody asks whose setup it is, and nothing is driven twice.
        Assert.DoesNotContain(driver.Calls, call => call.StartsWith("setup.", StringComparison.Ordinal) || call is "test.back" or "test.result" or "test.choose");
        Assert.DoesNotContain("(The engineer does not understand", driver.Talk, StringComparison.Ordinal);
    }

    /// <summary>More of them for a long check: WSR_EVENINGS=500.</summary>
    [Fact]
    public void Whatever_a_driver_does_the_practice_goes_on_and_what_he_likes_is_on_the_car()
    {
        var evenings = int.TryParse(Environment.GetEnvironmentVariable("WSR_EVENINGS"), out var many) ? many : 6;
        for (var seed = 0; seed < evenings; seed++)
        {
            var random = new Random(seed);
            T One<T>(params T[] all) => all[random.Next(all.Length)];
            var truth = One<Func<IReadOnlyDictionary<string, string>, CarTruth>>(WantsLessWing, static _ => new CarTruth(0.2f, 0.5f), static _ => new CarTruth(0, 0, 0.12f, FeelingPhase.Entry), static _ => default);
            var (language, sim, speaks) = (One("en", "pt-BR", "pt-PT", "es-ES", "es-419"), One(Sim.IRacing, Sim.LeMansUltimate), random.Next(3) > 0);
            var stage = Garage(language, sim, One(SessionKind.Practice, SessionKind.Testing), speaks, truth: truth);
            if (random.Next(2) == 0) stage.IsOwn();
            var driver = new GarageDriver(stage)
            {
                Tests = false, ByButtons = !speaks, Complaint = One("It pushes.", "The rear steps out."), IsBefore = One<bool?>(true, false, null), Wrong = 0.4f,
                Trouble = Enumerable.Range(1, 12).Where(_ => random.Next(4) == 0).ToDictionary(at => at, _ => One("slow lap", "forgets", "more")), Contents = Enumerable.Range(1, 12).ToDictionary(at => at, _ => One("One more.", "One more.", "It's fine now.")),
            }.Evening(150);
            var what = $"practice {seed}: {language} {sim} {(speaks ? "words" : "buttons")}\n{driver.Talk}";
            // Who goes out twice without the change does not want it, and hears no more about it.
            var isLeftAlone = driver.Calls.Contains("lead.still") && stage.Lab.ForAi().Test is null;
            Assert.True(isLeftAlone || driver.Calls.Last(call => call != "need.first") is "lead.done" or "lead.fine" or "setup.none", what);
            Assert.True(stage.Lab.ForAi().Test is null or { Phase: TestPhase.Done, IsOnCar: true }, what);
            foreach (var (before, now) in stage.Line.Heard.Zip(stage.Line.Heard.Skip(1))) Assert.False(before.Text == now.Text, $"\"{now.Text}\" twice\n{what}");
        }
    }

    [Fact]
    public void What_every_change_is_good_for_has_words_in_every_language()
    {
        foreach (var language in Enum.GetValues<Language>())
            foreach (var feeling in Enum.GetValues<Feeling>().Except([Feeling.Good, Feeling.Better, Feeling.Same, Feeling.Worse]))
            {
                var facts = new FactSheet(new(true, true), true).Block("test").Add("run", 2, FactKind.Laps).Block("feel").Word("helps", "against_" + Wsr.Engineer.Garage.GarageFacts.NameOf(feeling));
                Assert.NotNull(new Phrases(language, Wsr.Core.Settings.Character.CalmPro, new SpeakingTime(language)).Say("lead.why", facts));
            }
    }
}
