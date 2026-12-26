using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Tests;

namespace Wsr.Engineer.Tests.GarageTests;

/// <summary>"The car felt sleepy." He asks once what that means, and from then on he knows it.</summary>
public sealed class OwnWordsTalkTests
{
    private readonly KeptKnowledge _shelf = new();

    private GarageStage Garage(string language = "en", SessionKind kind = SessionKind.Practice, bool hears = true, bool isFixed = false)
    {
        var stage = new GarageStage(GarageSetups.Gt3(), kind: kind, set: settings => settings.Engineer.Language = language, car: "bmwm4gt3", cars: new CarLibrary(), shelf: _shelf, hears: hears, isFixed: isFixed);
        stage.IsOwn();
        stage.Live(10);
        return stage;
    }

    /// <summary>What he answers to it, in one text.</summary>
    private static string Tell(GarageStage stage, string words)
    {
        var from = stage.Line.Heard.Count;
        Assert.True(stage.Tell(words), $"\"{words}\" is not understood");
        return Heard(stage, from);
    }

    private static string Press(GarageStage stage, CommandKind button)
    {
        var from = stage.Line.Heard.Count;
        stage.Press(button);
        return Heard(stage, from);
    }

    private static string Heard(GarageStage stage, int from)
    {
        stage.Live(14);
        stage.Until(() => stage.Line.State == LineState.Silent, 20);
        return string.Join(' ', stage.Line.Heard.Skip(from).Select(heard => heard.Text));
    }

    [Theory]
    [InlineData("en", "The car felt sleepy.", "What do you mean by sleepy: the front slides, the rear slides, or something else?", "No grip at all, all four.",
        "Got it. Sleepy means no grip, front and rear.", "It's sleepy again on exit.", "Sleepy, so no grip, front and rear, on the exit.")]
    [InlineData("pt-BR", "Ficou boba.", "O que você quer dizer com boba: sai de frente, sai de traseira ou outra coisa?", "Sem aderência nenhuma, nas quatro.",
        "Entendi. Boba quer dizer falta de aderência na frente e atrás.", "O carro tá meio bobo na saída.", "Boba, ou seja, falta de aderência na frente e atrás, na retomada.")]
    [InlineData("pt-PT", "O carro está sonolento.", "O que queres dizer com sonolento: a frente escorrega, a traseira escorrega ou outra coisa?", "Não agarra, nem à frente nem atrás.",
        "Percebido. Sonolento quer dizer falta de aderência na frente e atrás.", "Está sonolento na entrada.", "Sonolento, ou seja, falta de aderência na frente e atrás, na entrada.")]
    [InlineData("es-ES", "Está nerviosa.", "¿Qué quieres decir con nerviosa: se va de morro, se va de atrás u otra cosa?", "No tiene agarre, ni delante ni detrás.",
        "Entendido. Nerviosa quiere decir falta de agarre en las cuatro.", "El coche está muy nervioso.", "Nerviosa, o sea, falta de agarre en las cuatro.")]
    [InlineData("es-419", "El auto quedó flojo.", "¿Qué quieres decir con flojo: se va de trompa, se va de cola u otra cosa?", "Sin agarre en las cuatro ruedas.",
        "Entendido. Flojo quiere decir falta de agarre en las cuatro.", "Está flojo a la salida.", "Flojo, o sea, falta de agarre en las cuatro, a la salida.")]
    public void He_asks_once_what_a_word_means_and_knows_it_on_the_next_evening(string language, string said, string question, string answer, string learned, string later, string used)
    {
        var stage = Garage(language);
        Assert.Equal(question, Tell(stage, said));
        Assert.StartsWith(learned, Tell(stage, answer), StringComparison.Ordinal);
        Assert.Equal((Feeling.NoGrip, FeelingPhase.Everywhere), stage.Lab.Words.Single() is var word ? (word.Means, word.Where) : default);
        // On another evening he says it along once, and then no more.
        stage = Garage(language);
        Assert.StartsWith(used, Tell(stage, later), StringComparison.Ordinal);
        Assert.DoesNotContain(used.Split(',')[0] + ",", Tell(stage, later), StringComparison.Ordinal);
    }

    /// <summary>What "sleepy" really meant: worn wet tyres on a drying track. He says it as one says it, with a "no" in the middle.</summary>
    [Theory]
    [InlineData("en", "The car felt sleepy.", "It had no grip any more.", "Got it. Sleepy means no grip, front and rear.")]
    [InlineData("pt-BR", "O carro tá com sono.", "Não tem mais aderência.", "Entendi. Sono quer dizer falta de aderência na frente e atrás.")]
    [InlineData("pt-BR", "The car felt sleepy.", "Não tinha mais grip nenhum.", "Entendi. Sleepy quer dizer falta de aderência na frente e atrás.")]
    [InlineData("pt-PT", "O carro estava a dormir.", "Já não agarrava nada.", "Percebido. A dormir quer dizer falta de aderência na frente e atrás.")]
    [InlineData("es-ES", "He notado el coche dormido.", "Ya no tenía agarre.", "Entendido. Dormido quiere decir falta de agarre en las cuatro.")]
    [InlineData("es-ES", "El coche va dormido.", "Que las cuatro ruedas no agarran.", "Entendido. Dormido quiere decir falta de agarre en las cuatro.")]
    [InlineData("es-419", "El auto anda dormido.", "No agarra más.", "Entendido. Dormido quiere decir falta de agarre en las cuatro.")]
    public void No_grip_any_more_is_a_meaning_and_not_a_no(string language, string said, string answer, string learned)
    {
        var stage = Garage(language);
        Tell(stage, said);
        Assert.StartsWith(learned, Tell(stage, answer), StringComparison.Ordinal);
    }

    [Fact]
    public void The_buttons_give_the_same_three_answers()
    {
        var stage = Garage();
        Tell(stage, "It feels dopey.");
        Assert.True(stage.Desk.TakesButtons);
        Assert.Equal(["The front slides", "The rear slides", "Something else"], stage.Desk.Card.Keys.Select(key => key.Meaning));
        Assert.Equal("Got it. Dopey means oversteer. Before or after you touch the throttle?", Press(stage, CommandKind.WorseThanBefore));
        Tell(stage, "It feels woolly.");
        Assert.Equal("Then tell me in other words what the car does.", Press(stage, CommandKind.SameAsBefore));
        Assert.StartsWith("Got it. Woolly means understeer, on the way in. Try this: ", Tell(stage, "The front gives up on entry."), StringComparison.Ordinal);
    }

    [Fact]
    public void A_wrong_meaning_is_corrected_as_often_as_he_wants_and_the_plan_with_it()
    {
        var stage = Garage();
        stage.GoOut();
        stage.Live(400);
        stage.ComeIn();
        stage.Live(10);
        Tell(stage, "It feels sleepy.");
        Tell(stage, "The front slides.");
        Assert.Equal("Got it. Sleepy means oversteer. Before or after you touch the throttle?", Tell(stage, "No, I mean the rear slides."));
        Assert.StartsWith("Got it. Sleepy means no grip, front and rear. Try this: ", Tell(stage, "No, no grip at all."), StringComparison.Ordinal);
        Assert.Equal("Then tell me in other words what the car does.", Tell(stage, "That's wrong."));
        Assert.StartsWith("Got it. Sleepy means understeer, on the way in.", Tell(stage, "It pushes on entry."), StringComparison.Ordinal);
        Assert.Equal([new OwnWord("sleepy", Feeling.Understeer, FeelingPhase.Entry, 0)], stage.Lab.Words);
        // What he has felt in the last run is noted once, as he means it.
        Assert.Equal([(Feeling.Understeer, FeelingPhase.Entry)], stage.Lab.ForAi().Said.Select(said => (said.Note.Feeling, said.Note.Phase)));
        Assert.Equal((Feeling.Understeer, FeelingPhase.Entry, TestPhase.Load), stage.Lab.View.Test is { } test ? (test.Complaint, test.Where, test.Phase) : default);
    }

    /// <summary>Only two words, but he was asked: the front, the rear or something else.</summary>
    [Fact]
    public void No_the_rear_is_enough_to_put_him_right()
    {
        var stage = Garage();
        Tell(stage, "It feels sleepy.");
        Tell(stage, "The front slides.");
        Assert.StartsWith("Got it. Sleepy means oversteer.", Tell(stage, "No, I mean the rear."), StringComparison.Ordinal);
        Assert.StartsWith("Got it. Sleepy means no grip, front and rear.", Tell(stage, "No, both."), StringComparison.Ordinal);
        Assert.StartsWith("Then tell me in other words", Tell(stage, "That's wrong."), StringComparison.Ordinal);
        Assert.StartsWith("Got it. Sleepy means understeer.", Tell(stage, "Not the rear, the front."), StringComparison.Ordinal);
        Assert.StartsWith("Then tell me in other words", Tell(stage, "No, the front is fine."), StringComparison.Ordinal);
        Assert.StartsWith("Got it. Sleepy means oversteer.", Tell(stage, "The rear."), StringComparison.Ordinal);
        Assert.StartsWith("Then tell me in other words", Tell(stage, "It's not the rear."), StringComparison.Ordinal);
    }

    /// <summary>"Sleepy" is a car without grip, and this time only its front. Then the plan is about the front.</summary>
    [Fact]
    public void Said_of_one_end_the_word_means_that_end()
    {
        var stage = Garage();
        stage.GoOut();
        stage.Live(400);
        stage.ComeIn();
        stage.Live(10);
        Tell(stage, "The front is sleepy on exit.");
        Tell(stage, "It reacts slowly.");
        Tell(stage, "No, it has no grip.");
        Assert.Equal(Feeling.NoGrip, stage.Lab.Words.Single().Means);
        Assert.Equal((Feeling.Understeer, FeelingPhase.Exit), stage.Lab.ForAi().Said.Single() is var said ? (said.Note.Feeling, said.Note.Phase) : default);
        stage = Garage();
        Assert.StartsWith("Sleepy, so oversteer, on the exit.", Tell(stage, "The rear is sleepy on exit."), StringComparison.Ordinal);
    }

    /// <summary>His question is open, and the driver wants to know something else, or tells of somebody else. That is no meaning.</summary>
    [Theory]
    [InlineData("en", "It feels sleepy.", "Who is in front?", "There's nobody ahead in your class.")]
    [InlineData("pt-BR", "Tá sonolento.", "Quem tá na frente?", "Não tem ninguém na sua frente na classe.")]
    [InlineData("es-ES", "Está dormido.", "¿Quién va delante?", "No hay nadie delante de ti en la clase.")]
    [InlineData("en", "It feels sleepy.", "The guy in front was slow.", "Then tell me in other words what the car does.")]
    [InlineData("pt-BR", "Tá sonolento.", "O cara da frente era lento.", "Então me diz com outras palavras o que o carro faz.")]
    public void What_he_asks_or_says_about_others_is_no_meaning(string language, string said, string answer, string back)
    {
        var stage = Garage(language);
        Tell(stage, said);
        Assert.Equal(back, Tell(stage, answer));
        Assert.Empty(stage.Lab.Words);
    }

    /// <summary>He does not want to talk about it now: then he is not asked to try other words.</summary>
    [Theory]
    [InlineData("en", "It feels sleepy.", "I'll tell you later.", "Understood.")]
    [InlineData("en", "It feels sleepy.", "It doesn't matter.", "Understood.")]
    [InlineData("en", "It feels sleepy.", "I'm going out now.", "Understood.")]
    [InlineData("pt-BR", "Tá sonolento.", "Depois.", "Entendido.")]
    [InlineData("pt-BR", "Tá sonolento.", "Tanto faz.", "Entendido.")]
    [InlineData("pt-PT", "Está sonolento.", "Digo-te depois.", "Entendido.")]
    [InlineData("es-ES", "Está dormido.", "Luego te digo.", "Recibido.")]
    [InlineData("es-419", "Está dormido.", "Voy a salir.", "Copiado.")]
    public void Not_now_is_the_end_of_it(string language, string said, string answer, string back)
    {
        var stage = Garage(language);
        Tell(stage, said);
        Assert.Equal(back, Tell(stage, answer));
        Assert.Empty(stage.Lab.Words);
        Assert.False(stage.Desk.TakesButtons);
    }

    /// <summary>To "what bothers you?" that says no more than what does not.</summary>
    [Fact]
    public void The_end_that_is_fine_is_no_complaint()
    {
        var stage = Garage();
        Tell(stage, "Let's test the setup, I have 45 minutes.");
        Assert.Equal("setup.complaint", stage.Said.Last());
        stage.Tell("The rear is fine.");
        stage.Live(14);
        Assert.DoesNotContain(stage.Lab.ForAi().Said, said => said.Note.Feeling == Feeling.Oversteer);
        Assert.NotEqual("setup.offer", stage.Said.Last());
    }

    /// <summary>What he proposes rests on what the word meant. Also a long time later, and for a word that he has known for weeks.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_new_meaning_changes_the_plan_that_is_on_the_table(bool isOld)
    {
        var stage = Garage();
        if (isOld)
        {
            stage.Lab.LearnWord("sleepy", Feeling.NoGrip, FeelingPhase.Everywhere);
            stage.Lab.UseWord("sleepy");
        }
        Tell(stage, "It feels sleepy.");
        if (!isOld) Tell(stage, "It has no grip.");
        stage.Live(90);
        Assert.Contains("springs", string.Join(' ', stage.Line.Heard.Select(heard => heard.Text)), StringComparison.Ordinal);
        var now = Tell(stage, "Sleepy means it reacts slowly.");
        Assert.StartsWith("Got it. Sleepy means slow reactions.", now, StringComparison.Ordinal);
        Assert.Contains("a quicker front", now + Tell(stage, "What's next?"), StringComparison.Ordinal);
        Assert.DoesNotContain("springs", now, StringComparison.Ordinal);
        // A plan for an evening goes with it too.
        stage = Garage();
        Tell(stage, "I have 45 minutes and it feels sleepy.");
        stage.Live(20);
        Assert.StartsWith("Got it. Sleepy means no grip, front and rear. I'd start with this", Tell(stage, "Sleepy means it has no grip."), StringComparison.Ordinal);
    }

    /// <summary>He hears what is to be changed, and only now notices what the engineer takes his word for. The test is not his any more.</summary>
    [Theory]
    [InlineData("en", "Sleepy means it has no grip.", "Got it. Sleepy means no grip, front and rear. This test is still against slow reactions. To end it, say stop the test.", "Stop the test.")]
    [InlineData("pt-BR", "Sleepy quer dizer sem aderência.", "Entendi. Sleepy quer dizer falta de aderência na frente e atrás. Esse teste ainda é contra reações lentas. Se não é mais isso, fala cancela o teste.", "Cancela o teste.")]
    [InlineData("pt-PT", "Sleepy quer dizer sem aderência.", "Percebido. Sleepy quer dizer falta de aderência na frente e atrás. Este teste ainda é contra reações lentas. Se já não é isso, diz cancela o teste.", "Cancela o teste.")]
    [InlineData("es-ES", "Sleepy significa sin agarre.", "Entendido. Sleepy quiere decir falta de agarre en las cuatro. Esta prueba sigue siendo contra reacciones lentas. Si ya no es eso, di cancela la prueba.", "Cancela la prueba.")]
    [InlineData("es-419", "Sleepy significa sin agarre.", "Entendido. Sleepy quiere decir falta de agarre en las cuatro. Esta prueba sigue siendo contra reacciones lentas. Si ya no es eso, di cancela la prueba.", "Cancela la prueba.")]
    public void A_new_meaning_in_a_running_test_is_not_passed_over(string language, string said, string back, string stop)
    {
        var stage = Garage(language);
        stage.Lab.LearnWord("sleepy", Feeling.SlowToReact, FeelingPhase.Everywhere);
        stage.Lab.Start(stage.Lab.Propose(setups: false, 45, thorough: false, Feeling.SlowToReact)!);
        stage.Live(10);
        Assert.Equal(back, Tell(stage, said));
        Assert.Equal(TestPhase.Drive, stage.Lab.ForAi().Test!.Phase);
        Tell(stage, stop);
        Assert.Equal(TestPhase.Done, stage.Lab.ForAi().Test?.Phase ?? TestPhase.Done);
    }

    /// <summary>He has explained the word, and answers the next question.</summary>
    [Theory]
    [InlineData("I mean, I have ten minutes.", "Before or after you touch the throttle?")]
    [InlineData("No time, sorry.", "Alright, not now.")]
    public void An_answer_to_the_next_question_is_no_correction(string answer, string back)
    {
        var stage = Garage();
        Tell(stage, "It feels sleepy.");
        Tell(stage, "The front slides.");
        Assert.StartsWith(back, Tell(stage, answer), StringComparison.Ordinal);
        Assert.Equal(Feeling.Understeer, stage.Lab.Words.Single().Means);
    }

    /// <summary>A long time later "no" is about something else.</summary>
    [Fact]
    public void A_no_to_another_question_changes_no_word()
    {
        var stage = Garage();
        Tell(stage, "It feels sleepy.");
        Tell(stage, "The front slides.");
        stage.Live(70);
        Tell(stage, "No, the rear slides.");
        Assert.Equal(Feeling.Understeer, stage.Lab.Words.Single().Means);
    }

    [Fact]
    public void Whoever_does_not_want_to_explain_is_left_alone()
    {
        var stage = Garage();
        Tell(stage, "It feels sleepy.");
        Assert.Equal("Understood.", Tell(stage, "Forget it."));
        // Not the same word again in this session.
        Assert.False(stage.Tell("It feels sleepy."));
        Tell(stage, "It feels grumpy.");
        stage.Live(160);
        // Two questions without an answer, and then none any more.
        Assert.False(stage.Tell("It feels moody."));
        Assert.Empty(stage.Lab.Words);
    }

    [Fact]
    public void Whoever_cannot_say_it_is_not_asked_a_third_time()
    {
        var stage = Garage();
        Tell(stage, "It feels sleepy.");
        Assert.Equal("Then tell me in other words what the car does.", Tell(stage, "I don't know."));
        Assert.Equal("Understood.", Tell(stage, "I don't know."));
        Tell(stage, "It feels floaty.");
        Assert.Equal("Then tell me in other words what the car does.", Tell(stage, "You know, like my grandmother on a Sunday."));
        Assert.False(stage.Tell("Like she had too much cake."));
        Assert.Empty(stage.Lab.Words);
    }

    /// <summary>The question came while he was in the kitchen. When he says the word again he wants to talk about it.</summary>
    [Fact]
    public void A_question_that_he_has_not_heard_comes_again_when_he_says_the_word_again()
    {
        var stage = Garage();
        Tell(stage, "It feels sleepy.");
        stage.Live(160);
        Assert.StartsWith("What do you mean by sleepy", Tell(stage, "It feels sleepy."), StringComparison.Ordinal);
        Assert.StartsWith("Got it.", Tell(stage, "No grip."), StringComparison.Ordinal);
    }

    /// <summary>"It was brutal" can be the car or the race. A brain knows, and without one he asks at worst once.</summary>
    [Theory]
    [InlineData("It's sleepy.")]
    [InlineData("It was gruesome.")]
    public void What_can_be_the_race_too_is_left_to_a_brain(string said)
    {
        var stage = Garage();
        stage.Director.CanThink = true;
        Assert.False(stage.Tell(said));
        Assert.StartsWith("What do you mean by sleepy", Tell(stage, "The car is sleepy."), StringComparison.Ordinal);
        Assert.StartsWith("What do you mean by", Tell(Garage(), said), StringComparison.Ordinal);
    }

    [Fact]
    public void Driving_off_ends_the_question_and_nothing_is_learned()
    {
        var stage = Garage();
        Tell(stage, "It feels sleepy.");
        stage.GoOut();
        stage.Live(30);
        // On the track nobody asks him anything, and what he says is no answer any more.
        Assert.False(stage.Tell("It feels sleepy."));
        Assert.Empty(stage.Lab.Words);
        stage.ComeIn();
        stage.Live(5);
        Assert.StartsWith("What do you mean by sleepy", Tell(stage, "It feels sleepy."), StringComparison.Ordinal);
    }

    [Fact]
    public void In_a_race_the_word_is_understood_without_a_question()
    {
        Garage().Lab.LearnWord("sleepy", Feeling.NoGrip, FeelingPhase.Everywhere);
        var stage = Garage(kind: SessionKind.Race);
        stage.GoOut();
        stage.Live(60);
        Assert.StartsWith("Sleepy, so no grip, front and rear, on the exit. Noted.", Tell(stage, "It's sleepy on exit."), StringComparison.Ordinal);
    }

    [Fact]
    public void What_he_has_told_beside_the_word_is_not_asked_again()
    {
        var stage = Garage();
        Tell(stage, "I have 45 minutes and it feels sleepy on exit.");
        Assert.StartsWith("Got it. Sleepy means no grip, front and rear. I'd start with this", Tell(stage, "No grip, front and rear."), StringComparison.Ordinal);
    }

    /// <summary>"What bothers you most?" "Sleepy." Alone the word says nothing, but here it is an answer.</summary>
    [Fact]
    public void The_question_before_it_gets_its_answer_with_the_word()
    {
        var stage = Garage();
        Assert.False(stage.Tell("Sleepy."));
        Tell(stage, "Let's test something.");
        Assert.StartsWith("What bothers you most", Tell(stage, "45 minutes."), StringComparison.Ordinal);
        Assert.StartsWith("What do you mean by sleepy", Tell(stage, "Sleepy."), StringComparison.Ordinal);
        Assert.StartsWith("What bothers you most", Tell(stage, "Never mind."), StringComparison.Ordinal);
        Assert.StartsWith("What do you mean by dopey", Tell(stage, "Dopey."), StringComparison.Ordinal);
        Assert.StartsWith("Got it. Dopey means oversteer. Before or after you touch the throttle?", Tell(stage, "The rear."), StringComparison.Ordinal);
    }

    /// <summary>How long he has and whose setup it is he says with words of any kind. None of them is about the car.</summary>
    [Theory]
    [InlineData("en", "Let's test the setup.", "Depends.")]
    [InlineData("pt-BR", "Vamos testar o acerto.", "Um tempinho.")]
    [InlineData("es-ES", "Quiero probar el reglaje.", "Un ratito.")]
    [InlineData("en", "Let's test the setup, I have 45 minutes, and it reacts slowly.", "Hymo.")]
    [InlineData("en", "Let's test the setup, I have 45 minutes, and it reacts slowly.", "It's Hymo.")]
    public void To_another_question_a_strange_word_is_no_word_for_the_car(string language, string wish, string answer)
    {
        var stage = new GarageStage(GarageSetups.Gt3(), set: settings => settings.Engineer.Language = language, car: "bmwm4gt3", cars: new CarLibrary(), shelf: _shelf);
        stage.Live(10);
        Tell(stage, wish);
        Assert.Equal(wish.Contains("45", StringComparison.Ordinal) ? "setup.origin" : "setup.time", stage.Said.Last());
        Assert.False(stage.Tell(answer));
    }

    [Fact]
    public void A_little_hour_is_an_hour()
    {
        var stage = Garage("pt-BR");
        Tell(stage, "Vamos testar o acerto.");
        Assert.Equal("O que mais incomoda: a frente, a traseira ou outra coisa?", Tell(stage, "Uma horinha."));
    }

    /// <summary>Whoever looks for his word says "I don't know" in between. That is not the answer "nothing".</summary>
    [Theory]
    [InlineData("en", "Let's test the setup, I have 45 minutes.", "It just feels, I don't know, sleepy.", "What do you mean by sleepy")]
    [InlineData("pt-BR", "Vamos testar o acerto, tenho 45 minutos.", "Ele tá, sei lá, meio bobo.", "O que você quer dizer com bobo")]
    [InlineData("es-ES", "Quiero probar el reglaje, tengo 45 minutos.", "No sé... está dormido.", "¿Qué quieres decir con dormido")]
    public void Looking_for_the_word_is_no_answer(string language, string wish, string said, string question)
    {
        var stage = Garage(language);
        Tell(stage, wish);
        Assert.Equal("setup.complaint", stage.Said.Last());
        Assert.StartsWith(question, Tell(stage, said), StringComparison.Ordinal);
    }

    [Fact]
    public void In_a_test_he_still_wants_to_know_whether_it_was_better()
    {
        var stage = GarageTalkTests.AtFirstChangeDriven();
        Assert.StartsWith("What do you mean by sleepy", Tell(stage, "It's sleepy."), StringComparison.Ordinal);
        Assert.StartsWith("Got it. Sleepy means understeer.", Tell(stage, "The front slides."), StringComparison.Ordinal);
        Assert.Equal("test.feeling", stage.Said.Last());
        Assert.Equal(TestPhase.Ask, stage.Lab.ForAi().Test!.Phase);
        Tell(stage, "Worse.");
        Assert.NotEqual(TestPhase.Ask, stage.Lab.ForAi().Test!.Phase);
    }

    /// <summary>He thinks about it, and nobody asks him something else meanwhile: "better" on the wheel means "the front slides" now.</summary>
    [Fact]
    public void In_a_test_there_is_never_more_than_one_question()
    {
        var stage = GarageTalkTests.AtFirstChangeDriven();
        Tell(stage, "It's more sleepy than before.");
        Assert.Equal("word.ask", stage.Said.Last());
        stage.Live(60);
        Assert.Equal("word.ask", stage.Said.Last());
        Press(stage, CommandKind.WorseThanBefore);
        Assert.Equal((Feeling.Oversteer, "test.feeling"), (stage.Lab.Words.Single().Means, stage.Said.Last()));
    }

    /// <summary>"Better, the same or worse?" A strange word alone says how much, and not what the car does.</summary>
    [Fact]
    public void How_much_better_it_was_is_no_word_for_the_car() => Assert.False(GarageTalkTests.AtFirstChangeDriven().Tell("Marginally."));

    [Fact]
    public void A_word_that_we_know_means_something_else_only_when_he_says_so()
    {
        var stage = Garage();
        Assert.StartsWith("Before or after you touch the throttle?", Tell(stage, "The rear is loose."), StringComparison.Ordinal);
        Assert.StartsWith("Got it. Loose means understeer.", Tell(stage, "With loose I mean the front slides."), StringComparison.Ordinal);
        Assert.StartsWith("Loose, so understeer.", Tell(stage, "It's loose."), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("It feels sleepy.", false)]
    [InlineData("Why is it so sleepy?", true)]     // a question is for somebody who can answer it
    [InlineData("It feels bmw.", true)]            // a car
    [InlineData("It feels awesome.", true)]
    [InlineData("The guy ahead is sleepy.", true)]
    [InlineData("I'm sleepy.", true)]
    public void Nobody_is_asked_about_what_is_no_word_for_the_car(string said, bool hears) => Assert.False(Garage(hears: hears).Tell(said));

    [Fact]
    public void No_name_is_ever_learned()
    {
        var stage = Garage();
        stage.Tell("With bmw I mean the front slides.");
        stage.Tell("With twelve I mean the front slides.");
        stage.Tell("With the I mean the front slides.");
        Assert.Empty(stage.Lab.Words);
    }

    [Fact]
    public void With_a_fixed_setup_the_word_is_learned_too()
    {
        var stage = Garage(isFixed: true);
        Tell(stage, "It feels sleepy.");
        Assert.StartsWith("Got it. Sleepy means no grip, front and rear. Noted.", Tell(stage, "No grip at all."), StringComparison.Ordinal);
    }

    [Fact]
    public void One_moment_and_another_wish_are_no_meaning()
    {
        var stage = Garage();
        Tell(stage, "It feels sleepy.");
        Assert.Equal("Understood.", Tell(stage, "One moment."));
        Assert.StartsWith("What bothers you most", Tell(stage, "I have 45 minutes for testing."), StringComparison.Ordinal);
        Assert.Empty(stage.Lab.Words);
    }
}
