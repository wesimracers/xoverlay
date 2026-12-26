using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>Which sentences save a film, and above all which do not.</summary>
public sealed class ClipWordsTests
{
    [Theory]
    [InlineData("Save the clip.")]
    [InlineData("Clip that!")]
    [InlineData("Can you save that clip, please?")]
    [InlineData("Save the last thirty seconds.")]
    [InlineData("save the last 30 seconds")]
    [InlineData("Record the last minute, please.")]
    [InlineData("Save the last couple of seconds.")]
    [InlineData("Make a clip.")]
    [InlineData("Save that.")]
    [InlineData("Capture this!")]
    [InlineData("Salva o clipe.")]
    [InlineData("Salva esse clipe, por favor!")]
    [InlineData("Você pode salvar os últimos trinta segundos?")]
    [InlineData("Grava isso.")]
    [InlineData("Faz um clipe.")]
    [InlineData("Guarda o vídeo.")]
    [InlineData("Guarda el clip.")]
    [InlineData("¡Graba eso!")]
    [InlineData("Haz un clip, por favor.")]
    [InlineData("Guarda los últimos treinta segundos.")]
    public void These_save_it(string said) => Assert.True(ClipWords.Asks(said), said);

    [Theory]
    [InlineData("Save fuel.")]
    [InlineData("Do I have to save fuel?")]
    [InlineData("How do I save the tyres?")]
    [InlineData("What did I lose in the last lap?")]
    [InlineData("Make it last thirty minutes.")]
    [InlineData("Keep the tyres.")]
    [InlineData("Take the last one.")]
    [InlineData("Keep that.")]
    [InlineData("I clipped the kerb.")]
    [InlineData("He clipped me in turn three.")]
    [InlineData("Clip.")]
    [InlineData("What was the last minute like?")]
    [InlineData("Take thirty litres.")]
    [InlineData("Economiza combustível.")]
    [InlineData("Guarda isso.")]
    [InlineData("Faz mais uma volta.")]
    [InlineData("Quanto falta?")]
    [InlineData("Guarda combustible.")]
    [InlineData("Haz una vuelta más.")]
    [InlineData("")]
    public void These_do_not(string said) => Assert.False(ClipWords.Asks(said), said);
}
