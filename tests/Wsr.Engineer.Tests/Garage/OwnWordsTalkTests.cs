using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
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
        return string.Join(' ', stage.Line.Heard.Skip(from).Select(heard => heard.Text));
    }

    [Theory]
    [InlineData("en", "The car felt sleepy.", "What do you mean by sleepy: the front slides, the rear slides, or something else?", "No grip at all, all four.",
        "Got it. Sleepy means no grip, front and rear. How long do you have for testing?", "It's sleepy again on exit.", "Sleepy, so no grip, front and rear, on the exit. How long do you have for testing?")]
    [InlineData("pt-BR", "Ficou boba.", "O que você quer dizer com boba: sai de frente, sai de traseira ou outra coisa?", "Sem aderência nenhuma, nas quatro.",
        "Entendi. Boba quer dizer falta de aderência na frente e atrás. Quanto tempo você tem pra testar?", "O carro tá meio bobo na saída.", "Boba, ou seja, falta de aderência na frente e atrás, na retomada. Quanto tempo você tem pra testar?")]
    [InlineData("pt-PT", "O carro está sonolento.", "O que queres dizer com sonolento: a frente escorrega, a traseira escorrega ou outra coisa?", "Não agarra, nem à frente nem atrás.",
        "Percebido. Sonolento quer dizer falta de aderência na frente e atrás. Quanto tempo tens para testar?", "Está sonolento na entrada.", "Sonolento, ou seja, falta de aderência na frente e atrás, na entrada. Quanto tempo tens para testar?")]
    [InlineData("es-ES", "Está nerviosa.", "¿Qué quieres decir con nerviosa: se va de morro, se va de atrás u otra cosa?", "No tiene agarre, ni delante ni detrás.",
        "Entendido. Nerviosa quiere decir falta de agarre delante y detrás. ¿Cuánto tiempo tienes para probar?", "El coche está muy nervioso.", "Nerviosa, o sea, falta de agarre delante y detrás. ¿Cuánto tiempo tienes para probar?")]
    [InlineData("es-419", "El auto quedó flojo.", "¿Qué quieres decir con flojo: se va de trompa, se va de cola u otra cosa?", "Sin agarre en las cuatro ruedas.",
        "Entendido. Flojo quiere decir falta de agarre adelante y atrás. ¿Cuánto tiempo tienes para probar?", "Está flojo a la salida.", "Flojo, o sea, falta de agarre adelante y atrás, a la salida. ¿Cuánto tiempo tienes para probar?")]
    public void He_asks_once_what_a_word_means_and_knows_it_on_the_next_evening(string language, string said, string question, string answer, string learned, string later, string used)
    {
        var stage = Garage(language);
        Assert.Equal(question, Tell(stage, said));
        Assert.Equal(learned, Tell(stage, answer));
        Assert.Equal((Feeling.NoGrip, FeelingPhase.Everywhere), stage.Lab.Words.Single() is var word ? (word.Means, word.Where) : default);
        // On another evening he says it along once, and then no more.
        stage = Garage(language);
        Assert.Equal(used, Tell(stage, later));
        Assert.DoesNotContain(used.Split(',')[0] + ",", Tell(stage, later), StringComparison.Ordinal);
    }

    [Fact]
    public void The_buttons_give_the_same_three_answers()
    {
        var stage = Garage();
        Tell(stage, "It feels dopey.");
        Assert.True(stage.Desk.TakesButtons);
        Assert.Equal(["The front slides", "The rear slides", "Something else"], stage.Desk.Card.Keys.Select(key => key.Meaning));
        Assert.Equal("Got it. Dopey means oversteer. How long do you have for testing?", Press(stage, CommandKind.WorseThanBefore));
        Tell(stage, "It feels woolly.");
        Assert.Equal("Then tell me in other words what the car does.", Press(stage, CommandKind.SameAsBefore));
        Assert.Equal("Got it. Woolly means understeer, on the way in. How long do you have for testing?", Tell(stage, "The front gives up on entry."));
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
        Assert.Equal("Got it. Sleepy means oversteer. How long do you have for testing?", Tell(stage, "No, I mean the rear slides."));
        Assert.Equal("Got it. Sleepy means no grip, front and rear. How long do you have for testing?", Tell(stage, "No, no grip at all."));
        Assert.Equal("Then tell me in other words what the car does.", Tell(stage, "That's wrong."));
        Assert.Equal("Got it. Sleepy means understeer, on the way in. How long do you have for testing?", Tell(stage, "It pushes on entry."));
        Assert.Equal([new OwnWord("sleepy", Feeling.Understeer, FeelingPhase.Entry, 0)], stage.Lab.Words);
        // What he has felt in the last run is noted once, as he means it.
        Assert.Equal([(Feeling.Understeer, FeelingPhase.Entry)], stage.Lab.ForAi().Said.Select(said => (said.Note.Feeling, said.Note.Phase)));
        Tell(stage, "45 minutes.");
        Assert.Equal((Feeling.Understeer, FeelingPhase.Entry), stage.Lab.Propose(setups: false, 45, thorough: false, Feeling.Understeer, FeelingPhase.Entry) is { } plan ? (plan.Complaint, plan.Where) : default);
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

    [Fact]
    public void A_word_that_we_know_means_something_else_only_when_he_says_so()
    {
        var stage = Garage();
        Assert.StartsWith("Copy, oversteer.", Tell(stage, "The rear is loose."), StringComparison.Ordinal);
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
