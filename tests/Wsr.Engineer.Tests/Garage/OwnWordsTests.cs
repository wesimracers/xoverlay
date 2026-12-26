using Wsr.Core.Setup;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Tests.Words;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.GarageTests;

/// <summary>His own words for the car, as they are read: which one is worth a question, and what one means that he has explained.</summary>
public sealed class OwnWordsTests
{
    private static readonly OwnWord[] His =
    [
        new("sleepy", Feeling.NoGrip, FeelingPhase.Exit, 1), new("loose", Feeling.Understeer, FeelingPhase.Everywhere, 1), new("boba", Feeling.NoGrip, FeelingPhase.Everywhere, 1), new("nerviosa", Feeling.Oversteer, FeelingPhase.Everywhere, 1),
        new("like a boat", Feeling.SlowToReact, FeelingPhase.Everywhere, 1),
    ];

    [Fact]
    public void A_word_that_nobody_knows_is_noticed_when_he_says_it_of_his_car()
    {
        var wrong = new List<string>();
        foreach (var line in Picture.Lines("puzzles.txt"))
        {
            var words = GarageWords.Read(line[1], Languages.Parse(line[0]));
            var found = words is not { Puzzle.Length: > 0, HasComplaint: false } ? "-" : words.About switch { GarageWords.Of.Nobody => $"alone {words.Puzzle}", GarageWords.Of.It => $"it {words.Puzzle}", _ => words.Puzzle };
            if (found != line[2]) wrong.Add($"{line[0]} \"{line[1]}\" is {line[2]}, not {found}");
        }
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Theory]
    [InlineData("en", "It feels sleepy.", Feeling.NoGrip, FeelingPhase.Exit)]
    [InlineData("en", "it's really sleepy on the way in", Feeling.NoGrip, FeelingPhase.Entry)]
    [InlineData("en", "sleepy again", Feeling.NoGrip, FeelingPhase.Exit)]
    [InlineData("en", "The rear is sleepy.", Feeling.Oversteer, FeelingPhase.Exit)]
    [InlineData("en", "The front end feels sleepy mid corner.", Feeling.Understeer, FeelingPhase.Middle)]
    [InlineData("en", "It's loose on exit.", Feeling.Understeer, FeelingPhase.Exit)]
    [InlineData("en", "The rear is loose.", Feeling.Understeer, FeelingPhase.Everywhere)]
    [InlineData("en", "It feels like a boat.", Feeling.SlowToReact, FeelingPhase.Everywhere)]
    [InlineData("pt-BR", "O carro tá meio bobo.", Feeling.NoGrip, FeelingPhase.Everywhere)]
    [InlineData("pt-PT", "Está boba na entrada.", Feeling.NoGrip, FeelingPhase.Entry)]
    [InlineData("pt-BR", "Tá sleepy.", Feeling.NoGrip, FeelingPhase.Exit)]
    [InlineData("es-ES", "El coche está muy nervioso.", Feeling.Oversteer, FeelingPhase.Everywhere)]
    [InlineData("es-419", "Nerviosa en la salida.", Feeling.Oversteer, FeelingPhase.Exit)]
    public void His_word_means_what_he_has_said_and_the_place_is_the_one_he_names_now(string language, string said, Feeling complaint, FeelingPhase where)
    {
        var words = GarageWords.Read(said, Languages.Parse(language), His)!;
        Assert.Equal((complaint, where, "", true), (words.Complaint, words.Where, words.Puzzle, words.HasComplaint));
        Assert.NotNull(words.Own);
    }

    /// <summary>However he puts it, once explained the word is understood.</summary>
    [Theory]
    [InlineData("en", "It got sleepy after five laps.")]
    [InlineData("en", "its sleepy")]
    [InlineData("en", "It's sleepier now.")]
    [InlineData("en", "I've got a sleepy rear again.")]
    [InlineData("en", "Our car is sleepy today.")]
    [InlineData("en", "With the new wing the car feels sleepy compared to yesterday.")]
    [InlineData("en", "Better, but still sleepy.")]
    [InlineData("en", "The tyres feel sleepy.")]
    [InlineData("pt-BR", "Eu acho que tá bobo.")]
    [InlineData("pt-BR", "Na saída tá bobo.")]
    [InlineData("pt-BR", "Na curva três tá bobo.")]
    [InlineData("pt-BR", "Tô sentindo ele bobo.")]
    [InlineData("pt-BR", "Por que tá tão bobo?")]
    [InlineData("pt-PT", "O carro está bobo outra vez.")]
    [InlineData("es-ES", "Creo que está nerviosa.")]
    [InlineData("es-ES", "A la salida está nervioso.")]
    [InlineData("es-ES", "Lo noto nervioso otra vez.")]
    [InlineData("es-419", "El auto se puso nervioso.")]
    public void His_word_is_understood_however_he_puts_it(string language, string said) => Assert.True(GarageWords.Read(said, Languages.Parse(language), His) is { HasComplaint: true, Own: not null });

    /// <summary>For each of them our own lists have a word that is read in the place of his.</summary>
    [Fact]
    public void His_word_can_stand_for_everything_that_we_know_of_a_car()
    {
        foreach (var (language, said) in new[] { (Language.English, "The car is a bit sleepy."), (Language.Brazil, "O carro está meio sleepy."), (Language.Spain, "El coche va muy sleepy.") })
            foreach (var means in Enum.GetValues<Feeling>().Where(OwnWord.CanMean))
                Assert.Equal((means, true), GarageWords.Read(said, language, [new("sleepy", means, FeelingPhase.Everywhere, 1)]) is { } words ? (words.Complaint, words.HasComplaint) : default);
    }

    [Theory]
    [InlineData("en", "I'm sleepy.")]
    [InlineData("en", "The guy ahead is sleepy.")]
    [InlineData("en", "He's sleepy.")]
    [InlineData("en", "It isn't sleepy any more.")]
    [InlineData("pt-BR", "Eu fiquei boba.")]
    [InlineData("pt-BR", "O cara da frente é bobo.")]
    [InlineData("es-ES", "Estoy nerviosa.")]
    [InlineData("es-ES", "El de delante va nervioso.")]
    [InlineData("en", "The driver in front was sleepy at the start.")]
    [InlineData("en", "The Porsche in front is sleepy.")]
    [InlineData("en", "The safety car is sleepy.")]
    [InlineData("en", "My brother's car feels sleepy.")]
    [InlineData("pt-BR", "O piloto da frente tá bobo.")]
    [InlineData("pt-BR", "O Porsche da frente tá bobo.")]
    [InlineData("pt-BR", "Fiz uma coisa boba.")]
    [InlineData("es-ES", "Su coche está nervioso.")]
    public void Said_of_somebody_else_it_is_no_complaint(string language, string said) => Assert.False(GarageWords.Read(said, Languages.Parse(language), His) is { HasComplaint: true });

    /// <summary>"Hard" and "heavy" are words for his car now, and still for everything else.</summary>
    [Theory]
    [InlineData("en", "It was a hard race.")]
    [InlineData("en", "It was a hard fight.")]
    [InlineData("en", "It's hard to say.")]
    [InlineData("en", "The hard tyres are faster.")]
    [InlineData("en", "It's heavy rain.")]
    [InlineData("en", "Heavy rain is coming.")]
    [InlineData("pt-BR", "Coloca pneu macio.")]
    [InlineData("pt-BR", "Os pneus macios são melhores?")]
    [InlineData("es-ES", "El neumático blando es mejor.")]
    public void An_ordinary_word_of_his_keeps_its_meaning_elsewhere(string language, string said)
    {
        OwnWord[] ordinary = [.. new[] { "hard", "heavy", "macio", "blando" }.Select(word => new OwnWord(word, Feeling.NoGrip, FeelingPhase.Everywhere, 1))];
        Assert.False(GarageWords.Read(said, Languages.Parse(language), ordinary) is { HasComplaint: true });
        Assert.True(GarageWords.Read("It feels hard and heavy.", Language.English, ordinary) is { HasComplaint: true });
    }

    /// <summary>What he says to "what do you mean by sleepy: the front slides, the rear slides, or something else?"</summary>
    [Theory]
    [InlineData("en", "It has no grip any more.", Feeling.NoGrip)]
    [InlineData("en", "The tyres don't grip any more.", Feeling.NoGrip)]
    [InlineData("en", "It lost all its grip.", Feeling.NoGrip)]
    [InlineData("en", "It's like it's on ice.", Feeling.NoGrip)]
    [InlineData("en", "Everywhere.", Feeling.NoGrip)]
    [InlineData("en", "It slides everywhere.", Feeling.NoGrip)]
    [InlineData("en", "All four wheels slide.", Feeling.NoGrip)]
    [InlineData("en", "It doesn't turn any more.", Feeling.Understeer)]
    [InlineData("en", "The rear doesn't hold.", Feeling.Oversteer)]
    [InlineData("en", "The second one.", Feeling.Oversteer)]
    [InlineData("en", "Not the front, the rear.", Feeling.Oversteer)]
    [InlineData("en", "The front, not the rear.", Feeling.Understeer)]
    [InlineData("en", "It's not the front.", Feeling.Good)]
    [InlineData("pt-BR", "Não tem mais aderência.", Feeling.NoGrip)]
    [InlineData("pt-BR", "Não tinha mais grip nenhum.", Feeling.NoGrip)]
    [InlineData("pt-BR", "Não segura mais.", Feeling.NoGrip)]
    [InlineData("pt-BR", "Escorrega as quatro.", Feeling.NoGrip)]
    [InlineData("pt-BR", "Não é a frente, é a traseira.", Feeling.Oversteer)]
    [InlineData("pt-BR", "Não é a frente.", Feeling.Good)]
    [InlineData("pt-PT", "Já não agarra.", Feeling.NoGrip)]
    [InlineData("pt-PT", "Demora a reagir.", Feeling.SlowToReact)]
    [InlineData("es-ES", "Ya no tiene agarre.", Feeling.NoGrip)]
    [InlineData("es-ES", "No tenía nada de agarre.", Feeling.NoGrip)]
    [InlineData("es-ES", "Ni el morro ni la trasera.", Feeling.Good)]
    [InlineData("es-419", "No tiene más grip.", Feeling.NoGrip)]
    [InlineData("es-419", "Se va de las dos puntas.", Feeling.NoGrip)]
    [InlineData("en", "A bit of both.", Feeling.NoGrip)]
    [InlineData("pt-BR", "Um pouco dos dois.", Feeling.NoGrip)]
    [InlineData("pt-PT", "Os quatro pneus.", Feeling.NoGrip)]
    [InlineData("es-ES", "Un poco de los dos.", Feeling.NoGrip)]
    // Which end slides is the one that he names, wherever it stands in the sentence.
    [InlineData("en", "The front just slides.", Feeling.Understeer)]
    [InlineData("en", "It slides at the front.", Feeling.Understeer)]
    [InlineData("en", "The front end is sliding.", Feeling.Understeer)]
    [InlineData("en", "The front end just slides away.", Feeling.Understeer)]
    [InlineData("en", "The front wheels are sliding.", Feeling.Understeer)]
    [InlineData("en", "The front starts to slide.", Feeling.Understeer)]
    [InlineData("en", "It slides, but only the front.", Feeling.Understeer)]
    [InlineData("en", "It's the front that slides, not the rear.", Feeling.Understeer)]
    [InlineData("en", "It's sliding at the back.", Feeling.Oversteer)]
    [InlineData("en", "It slides.", Feeling.Oversteer)]
    [InlineData("en", "It has no grip, only at the front.", Feeling.Understeer)]
    [InlineData("en", "The fronts slide.", Feeling.Understeer)]
    [InlineData("en", "The rear slides, not the front.", Feeling.Oversteer)]
    [InlineData("pt-BR", "A frente tá solta.", Feeling.Understeer)]
    [InlineData("pt-BR", "Os pneus dianteiros escorregam.", Feeling.Understeer)]
    [InlineData("es-ES", "El morro está suelto.", Feeling.Understeer)]
    [InlineData("es-ES", "Las ruedas delanteras deslizan.", Feeling.Understeer)]
    // The end that is fine is not the one that slides.
    [InlineData("en", "The rear is fine, it's the front.", Feeling.Understeer)]
    [InlineData("en", "The front feels really good but the rear doesn't.", Feeling.Oversteer)]
    [InlineData("en", "It's stable at the rear, more the front.", Feeling.Understeer)]
    [InlineData("en", "The rear is fine.", Feeling.Good)]
    [InlineData("en", "The front is fine, but it slides.", Feeling.Oversteer)]
    [InlineData("en", "The front bites, but it slides.", Feeling.Oversteer)]
    [InlineData("en", "It's loose and the front is slow.", Feeling.Oversteer)]
    [InlineData("en", "With more front wing it's loose.", Feeling.Oversteer)]
    [InlineData("en", "On the front straight it slides.", Feeling.Oversteer)]
    [InlineData("en", "The rear slides, then the front.", Feeling.Oversteer)]
    [InlineData("pt-BR", "Com mais asa na frente tá solto.", Feeling.Oversteer)]
    [InlineData("en", "The rear isn't good.", Feeling.Oversteer)]
    [InlineData("en", "The front, yes.", Feeling.Understeer)]
    [InlineData("en", "Okay, the front.", Feeling.Understeer)]
    [InlineData("pt-BR", "A traseira tá boa, é a frente.", Feeling.Understeer)]
    [InlineData("pt-PT", "A frente está ótima, a traseira não.", Feeling.Oversteer)]
    [InlineData("pt-BR", "A frente tá boa.", Feeling.Good)]
    [InlineData("es-ES", "La trasera va bien, es el morro.", Feeling.Understeer)]
    [InlineData("es-419", "La trompa está muy bien, la cola no.", Feeling.Oversteer)]
    [InlineData("es-ES", "La trasera va bien.", Feeling.Good)]
    [InlineData("en", "More the front than the rear.", Feeling.Understeer)]
    [InlineData("en", "The rear more than the front.", Feeling.Oversteer)]
    [InlineData("pt-BR", "Mais a traseira do que a frente.", Feeling.Oversteer)]
    [InlineData("es-ES", "Más el morro que la trasera.", Feeling.Understeer)]
    [InlineData("en", "The rear wants to overtake the front.", Feeling.Oversteer)]
    [InlineData("en", "It's a bit pushy.", Feeling.Understeer)]
    [InlineData("en", "The rear wanders.", Feeling.Oversteer)]
    [InlineData("en", "I don't trust the rear.", Feeling.Oversteer)]
    [InlineData("en", "I can't feel the front.", Feeling.Understeer)]
    [InlineData("en", "It's all over the shop.", Feeling.NoGrip)]
    [InlineData("en", "Andersteer.", Feeling.Understeer)]
    [InlineData("pt-BR", "Não confio na traseira.", Feeling.Oversteer)]
    [InlineData("pt-BR", "Tá soltando.", Feeling.Oversteer)]
    [InlineData("pt-BR", "O carro tá muito traseiro.", Feeling.Oversteer)]
    [InlineData("pt-BR", "Tá dianteiro demais na entrada.", Feeling.Understeer)]
    [InlineData("pt-BR", "Tá arrastando a frente.", Feeling.Understeer)]
    [InlineData("pt-BR", "Dá uma chicotada.", Feeling.Snappy)]
    [InlineData("pt-BR", "O desgaste tá no pneu traseiro.", Feeling.Good)]
    [InlineData("pt-BR", "Não para de sair de frente.", Feeling.Understeer)]
    [InlineData("es-ES", "No para de irse de morro, no tiene morro.", Feeling.Understeer)]
    [InlineData("en", "It won't stop sliding.", Feeling.Oversteer)]
    [InlineData("pt-BR", "A traseira do carro escapa.", Feeling.Oversteer)]
    [InlineData("pt-BR", "Tá saindo de bunda.", Feeling.Oversteer)]
    [InlineData("pt-PT", "A frente do carro foge.", Feeling.Understeer)]
    [InlineData("es-ES", "La trasera del coche se va.", Feeling.Oversteer)]
    [InlineData("pt-PT", "Não sinto a frente.", Feeling.Understeer)]
    [InlineData("es-ES", "No me fío de la trasera.", Feeling.Oversteer)]
    [InlineData("es-419", "No siento la trompa.", Feeling.Understeer)]
    [InlineData("en", "All of it.", Feeling.NoGrip)]
    [InlineData("pt-PT", "Foge tudo.", Feeling.NoGrip)]
    [InlineData("es-ES", "Se va todo.", Feeling.NoGrip)]
    // What he takes back does not count.
    [InlineData("en", "The rear. No, the front.", Feeling.Understeer)]
    [InlineData("en", "The front, I mean the rear.", Feeling.Oversteer)]
    [InlineData("en", "The front slides, no, the rear.", Feeling.Oversteer)]
    [InlineData("en", "The front slides... sorry, the rear slides.", Feeling.Oversteer)]
    [InlineData("en", "It pushes, no wait, it's loose.", Feeling.Oversteer)]
    [InlineData("en", "No grip, no, only the front.", Feeling.Understeer)]
    [InlineData("en", "It's not the front or the rear.", Feeling.Good)]
    [InlineData("pt-BR", "A frente não, a traseira.", Feeling.Oversteer)]
    [InlineData("pt-BR", "A frente não.", Feeling.Good)]
    [InlineData("pt-BR", "Sai de frente, não, sai de traseira.", Feeling.Oversteer)]
    [InlineData("pt-PT", "A frente, digo, a traseira.", Feeling.Oversteer)]
    [InlineData("es-ES", "El morro no, la trasera.", Feeling.Oversteer)]
    [InlineData("es-ES", "La trasera, mejor dicho, el morro.", Feeling.Understeer)]
    [InlineData("es-419", "La trompa no, la cola.", Feeling.Oversteer)]
    // That only asks whether we agree.
    [InlineData("es-ES", "El morro, ¿no?", Feeling.Understeer)]
    [InlineData("pt-BR", "A frente, não é?", Feeling.Understeer)]
    // Which of the two, and not when or where.
    [InlineData("pt-BR", "A primeira.", Feeling.Understeer)]
    [InlineData("es-ES", "La segunda.", Feeling.Oversteer)]
    [InlineData("en", "After the apex.", Feeling.Good)]
    [InlineData("pt-BR", "Depois.", Feeling.Good)]
    [InlineData("pt-BR", "Depois do ápice.", Feeling.Good)]
    [InlineData("es-ES", "Luego.", Feeling.Good)]
    [InlineData("es-419", "Después te digo.", Feeling.Good)]
    // Its front or its rear, but nothing of what it does.
    [InlineData("en", "I changed the front wing.", Feeling.Good)]
    [InlineData("pt-BR", "Mudei a asa da frente.", Feeling.Good)]
    [InlineData("es-ES", "He cambiado el alerón delantero.", Feeling.Good)]
    [InlineData("en", "How are the fronts?", Feeling.Good)]
    [InlineData("en", "What about the rear?", Feeling.Good)]
    [InlineData("en", "The rear, I think?", Feeling.Oversteer)]
    [InlineData("pt-BR", "Que é a frente.", Feeling.Understeer)]
    [InlineData("es-ES", "Que es la trasera.", Feeling.Oversteer)]
    [InlineData("es-419", "Que la cola baila.", Feeling.Oversteer)]
    public void What_he_explains_it_with_is_understood_as_people_say_it(string language, string said, Feeling means) => Assert.Equal(means, GarageWords.Read(said, Languages.Parse(language))?.Meant ?? Feeling.Good);

    /// <summary>"The understeer is gone" is good news, "the grip is gone" is not.</summary>
    [Theory]
    [InlineData("en", "It doesn't understeer any more.")]
    [InlineData("pt-BR", "Não sai mais de frente.")]
    [InlineData("es-ES", "Ya no subvira.")]
    [InlineData("es-ES", "Ha dejado de subvirar.")]
    [InlineData("pt-BR", "Não tá mais traseiro.")]
    public void What_is_over_is_no_complaint(string language, string said) => Assert.False(GarageWords.Read(said, Languages.Parse(language))!.HasComplaint);

    /// <summary>Whatever he calls it himself, the driver can say it back to him.</summary>
    [Fact]
    public void The_engineers_own_words_for_the_car_are_understood()
    {
        var wrong = new List<string>();
        foreach (var language in Enum.GetValues<Language>())
            foreach (var means in Enum.GetValues<Feeling>().Where(OwnWord.CanMean))
            {
                var name = Speaker.For(language).Say(new Wsr.Engineer.Facts.FactSheet(default, sendNames: false).Block("feel").Feel(means, FeelingPhase.Everywhere).Facts.Single());
                if (GarageWords.Read(name!, language) is var heard && (heard?.Meant, heard?.Where) != (means, FeelingPhase.Everywhere)) wrong.Add($"{language} \"{name}\" is {means}, not {heard?.Meant} {heard?.Where}");
            }
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    /// <summary>A slippery road is no setup work, and neither is a tidy one.</summary>
    [Theory]
    [InlineData("en", "The track is slippery.")]
    [InlineData("en", "Is it slippery out there?")]
    [InlineData("en", "The car is predictable.")]
    [InlineData("pt-BR", "A pista tá escorregadia.")]
    [InlineData("pt-BR", "A pista não tem grip.")]
    [InlineData("pt-BR", "Tô salvando combustível.")]
    [InlineData("pt-BR", "A corrida é na Espanha.")]
    [InlineData("es-ES", "La pista está resbaladiza.")]
    [InlineData("es-ES", "Estoy salvando gasolina.")]
    [InlineData("en", "I slide back to eighth.")]
    [InlineData("en", "It handles like a shopping cart.")]
    public void What_is_not_about_the_car_is_no_complaint(string language, string said) => Assert.False(GarageWords.Read(said, Languages.Parse(language)) is { HasComplaint: true });

    /// <summary>He has written nonsense on the page: "the car" is still the car, and "better" an answer.</summary>
    [Fact]
    public void A_small_word_on_the_page_changes_nothing()
    {
        OwnWord[] nonsense = [.. new[] { "car", "the", "5", "better", "yes" }.Select(word => new OwnWord(word, Feeling.Bouncy, FeelingPhase.Everywhere, 0))];
        Assert.Equal((Feeling.Better, false), GarageWords.Read("Much better.", Language.English, nonsense) is { } better ? (better.Compares(false), better.HasComplaint) : default);
        Assert.False(GarageWords.Read("Yes.", Language.English, nonsense)!.HasComplaint);
        Assert.Equal(Feeling.Understeer, GarageWords.Read("The car pushes in turn 5.", Language.English, nonsense)!.Complaint);
        Assert.False(GarageWords.Read("The car is fine.", Language.English, nonsense)!.HasComplaint);
    }

    [Theory]
    [InlineData("en", "No grip at all, all four.", Feeling.NoGrip, FeelingPhase.Everywhere)]
    [InlineData("en", "it has no grip, front and rear, on exit", Feeling.NoGrip, FeelingPhase.Exit)]
    [InlineData("en", "The front and the rear slide.", Feeling.NoGrip, FeelingPhase.Everywhere)]
    [InlineData("en", "It slides on all four.", Feeling.NoGrip, FeelingPhase.Everywhere)]
    [InlineData("en", "no grip at the rear", Feeling.Oversteer, FeelingPhase.Everywhere)]
    [InlineData("en", "The front has no grip on entry.", Feeling.Understeer, FeelingPhase.Entry)]
    [InlineData("en", "The front slides on entry and the rear on exit.", Feeling.Understeer, FeelingPhase.Entry)]
    [InlineData("en", "It understeers in both corners.", Feeling.Understeer, FeelingPhase.Everywhere)]
    [InlineData("pt-BR", "Sem aderência nenhuma, nas quatro.", Feeling.NoGrip, FeelingPhase.Everywhere)]
    [InlineData("pt-BR", "Falta grip na frente e atrás.", Feeling.NoGrip, FeelingPhase.Everywhere)]
    [InlineData("pt-PT", "Não agarra, nem à frente nem atrás.", Feeling.NoGrip, FeelingPhase.Everywhere)]
    [InlineData("pt-PT", "Perdeu a aderência à saída.", Feeling.NoGrip, FeelingPhase.Exit)]
    [InlineData("es-ES", "No tiene agarre, ni delante ni detrás.", Feeling.NoGrip, FeelingPhase.Everywhere)]
    [InlineData("es-ES", "Sin agarre en las cuatro ruedas.", Feeling.NoGrip, FeelingPhase.Everywhere)]
    [InlineData("es-419", "No agarra, adelante y atrás.", Feeling.NoGrip, FeelingPhase.Everywhere)]
    [InlineData("es-419", "Falta agarre atrás.", Feeling.Oversteer, FeelingPhase.Everywhere)]
    public void No_grip_is_no_grip_at_both_ends_unless_he_names_one(string language, string said, Feeling complaint, FeelingPhase where)
    {
        var words = GarageWords.Read(said, Languages.Parse(language));
        Assert.Equal((complaint, where, true), (words?.Complaint, words?.Where, words?.HasComplaint == true));
    }

    [Theory]
    [InlineData("en", "With sleepy I mean no grip on exit.", "sleepy", Feeling.NoGrip, FeelingPhase.Exit, true)]
    [InlineData("en", "sleepy means the front slides", "sleepy", Feeling.Understeer, FeelingPhase.Everywhere, true)]
    [InlineData("en", "It feels sleepy, I mean no grip at all.", "sleepy", Feeling.NoGrip, FeelingPhase.Everywhere, false)]
    [InlineData("en", "When I say loose, I mean the front.", "loose", Feeling.Understeer, FeelingPhase.Everywhere, true)]
    [InlineData("pt-BR", "Com boba eu quero dizer sem aderência.", "boba", Feeling.NoGrip, FeelingPhase.Everywhere, true)]
    [InlineData("pt-PT", "Boba quer dizer que foge de frente na entrada.", "boba", Feeling.Understeer, FeelingPhase.Entry, true)]
    [InlineData("es-ES", "Con nerviosa quiero decir que se va de atrás.", "nerviosa", Feeling.Oversteer, FeelingPhase.Everywhere, true)]
    [InlineData("es-419", "Bobo significa sin agarre.", "bobo", Feeling.NoGrip, FeelingPhase.Everywhere, true)]
    [InlineData("es-ES", "Tonto quiere decir que es el morro.", "tonto", Feeling.Understeer, FeelingPhase.Everywhere, true)]
    [InlineData("pt-BR", "Pra mim boba quer dizer que é a traseira.", "boba", Feeling.Oversteer, FeelingPhase.Everywhere, true)]
    public void He_can_explain_a_word_himself(string language, string said, string word, Feeling means, FeelingPhase where, bool isOnlyThat)
    {
        var words = GarageWords.Read(said, Languages.Parse(language));
        Assert.Equal((word, means, where, isOnlyThat), (words?.Defines, words?.Complaint, words?.Where, words?.About == GarageWords.Of.Nobody));
    }

    [Theory]
    [InlineData("en", "No, I mean the rear slides.")]
    [InlineData("en", "The car is loose, I mean the rear slides.")]
    [InlineData("en", "That means no grip.")]
    [InlineData("pt-BR", "Não, quero dizer sai de frente.")]
    [InlineData("es-ES", "No, quiero decir que subvira.")]
    [InlineData("en", "Dude, I mean, the rear slides.")]
    [InlineData("pt-BR", "Mano, quer dizer, sai de frente.")]
    public void Without_a_word_it_explains_none(string language, string said) => Assert.Equal("", GarageWords.Read(said, Languages.Parse(language))!.Defines);
}
