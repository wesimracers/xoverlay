using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.Words;

/// <summary>He gives a corner a name with his voice: which sentences do that, and which only sound like it.</summary>
public sealed class CornerWordsTests
{
    [Theory]
    [InlineData("en", "Call this corner Karussell.", 0, "Karussell")]
    [InlineData("en", "please call that corner the Karussell from now on", 0, "Karussell")]
    [InlineData("en", "Turn five is Karussell.", 5, "Karussell")]
    [InlineData("en", "Let's call turn twelve the Bus Stop.", 12, "Bus Stop")]
    [InlineData("en", "call turn 5 slippery when wet", 5, "slippery when wet")]
    [InlineData("en", "This corner is called St. Dévote.", 0, "St. Dévote")]
    [InlineData("en", "Call this corner turn five.", 0, "5")]
    [InlineData("en", "Call this corner five.", 0, "5")]
    [InlineData("en", "Call this corner number five.", 0, "5")]
    [InlineData("en", "Call this corner Esses one.", 0, "Esses one")]
    [InlineData("pt-BR", "Vamos chamar essa curva de Karussell.", 0, "Karussell")]
    [InlineData("pt-PT", "Podes chamar a esta curva Karussell?", 0, "Karussell")]
    [InlineData("pt-BR", "Não, chama essa curva de Karussell.", 0, "Karussell")]
    [InlineData("es-419", "No, llama a esta curva Karussell.", 0, "Karussell")]
    [InlineData("es-ES", "Vamos a llamar a la curva cinco Karussell.", 5, "Karussell")]
    [InlineData("pt-BR", "Chama essa curva de Karussell.", 0, "Karussell")]
    [InlineData("pt-BR", "a curva cinco se chama S do Senna", 5, "S do Senna")]
    [InlineData("pt-BR", "Essa curva é a Tamburello.", 0, "Tamburello")]
    [InlineData("pt-PT", "Chama a esta curva Karussell, por favor.", 0, "Karussell")]
    [InlineData("pt-PT", "A curva cinco chama-se Parabólica.", 5, "Parabólica")]
    [InlineData("es-ES", "Llama a esta curva Karussell.", 0, "Karussell")]
    [InlineData("es-ES", "La curva cinco es la Horquilla.", 5, "Horquilla")]
    [InlineData("es-ES", "La curva cinco es una horquilla.", 0, null)]                    // that only says how it is
    [InlineData("es-419", "Esta curva se llama Curvón, gracias.", 0, "Curvón")]
    [InlineData("es-419", "La curva cinco es Karussell.", 5, "Karussell")]
    [InlineData("es-ES", "La curva uno es La Source.", 1, "La Source")]
    [InlineData("pt-PT", "Call this corner Karussell.", 0, "Karussell")]
    // They say how a corner is, or ask for it.
    [InlineData("en", "Turn five is tricky.", 0, null)]
    [InlineData("en", "Turn five is Slow.", 0, null)]
    [InlineData("en", "Turn five is Brutal.", 0, null)]
    [InlineData("en", "Turn five is Karussell?", 0, null)]
    [InlineData("en", "Is turn five Karussell?", 0, null)]
    [InlineData("en", "Don't call this corner Karussell.", 0, null)]
    [InlineData("en", "What about turn five?", 0, null)]
    [InlineData("en", "I call it a day.", 0, null)]
    [InlineData("en", "Call this corner whatever you like but please do it before the race begins", 0, null)]
    [InlineData("en", "Call this corner.", 0, null)]
    [InlineData("pt-BR", "A curva cinco é difícil.", 0, null)]
    [InlineData("pt-BR", "Não chama essa curva de Karussell.", 0, null)]
    [InlineData("pt-BR", "Como se chama essa curva?", 0, null)]
    [InlineData("es-ES", "¿Cómo se llama esta curva?", 0, null)]
    [InlineData("es-ES", "La curva cinco es muy lenta.", 0, null)]
    public void A_name_is_taken_only_from_a_sentence_that_gives_one(string language, string said, int turn, string? name)
    {
        var heard = Hearing.Understand(said, Languages.Parse(language), []);
        if (name is null) Assert.NotEqual(HeardKind.NameCorner, heard.Kind);
        else Assert.Equal((HeardKind.NameCorner, turn, name), (heard.Kind, heard.Corner, heard.Topic));
    }
}
