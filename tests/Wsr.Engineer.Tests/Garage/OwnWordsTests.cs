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
            var found = words is not { Puzzle.Length: > 0, HasComplaint: false } ? "-" : words.IsBare ? $"alone {words.Puzzle}" : words.Puzzle;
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
    public void Said_of_somebody_else_it_is_no_complaint(string language, string said) => Assert.False(GarageWords.Read(said, Languages.Parse(language), His) is { HasComplaint: true });

    /// <summary>He has written nonsense on the page: "the car" is still the car.</summary>
    [Fact]
    public void A_small_word_on_the_page_changes_nothing()
    {
        OwnWord[] nonsense = [new("car", Feeling.Bouncy, FeelingPhase.Everywhere, 0), new("the", Feeling.Bouncy, FeelingPhase.Everywhere, 0), new("5", Feeling.Bouncy, FeelingPhase.Everywhere, 0)];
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
    public void He_can_explain_a_word_himself(string language, string said, string word, Feeling means, FeelingPhase where, bool isOnlyThat)
    {
        var words = GarageWords.Read(said, Languages.Parse(language));
        Assert.Equal((word, means, where, isOnlyThat), (words?.Defines, words?.Complaint, words?.Where, words?.IsBare == true));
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
