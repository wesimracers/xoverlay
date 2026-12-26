using Wsr.Engineer.Ears;

namespace Wsr.Engineer.Tests;

/// <summary>The better ears without their model: what it gets to see, and what is made of what it says.</summary>
public sealed class WordWriterTests
{
    // ---- the picture of a sound ----

    /// <summary>The values are those of the program with which the model was made. One that is a little off would not show in any other way than that he understands less.</summary>
    [Fact]
    public void A_sound_looks_the_way_the_model_has_learnt_it()
    {
        var sound = Enumerable.Range(0, 4000).Select(i => i / 16000.0).Select(t => (float)((0.3 * Math.Sin(2 * Math.PI * 440 * t) * Math.Exp(-3 * t)) + (0.1 * Math.Sin(2 * Math.PI * (1000 + (6000 * t)) * t)))).ToArray();
        var picture = SoundPicture.Of(sound, out var steps);
        Assert.Equal((25, 128 * 25), (steps, picture.Length));
        foreach (var (band, step, value) in new[] { (0, 0, 3.8478), (5, 3, -0.2444), (20, 10, 0.2035), (40, 0, 3.3544), (40, 24, 0.8663), (77, 12, 2.1826), (100, 7, -0.453), (127, 24, 0.1301) })
            Assert.Equal(value, picture[(band * steps) + step], 0.002);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 1)]
    [InlineData(16000, 100)]
    public void Silence_and_a_click_have_a_picture_too(int length, int steps)
    {
        var picture = SoundPicture.Of(new float[length], out var got);
        Assert.Equal(steps, got);
        Assert.All(picture, value => Assert.True(float.IsFinite(value)));
    }

    // ---- what is made of it ----

    [Fact]
    public void What_it_is_sure_of_is_written_once()
    {
        var model = new Model().Says("unklang", "▁Box ▁this ▁lap .");
        Assert.Equal(("Box this lap.", ""), Hear(model));
        Assert.Equal(["unklang"], model.Asked);
    }

    /// <summary>Of 405 people who say "no" 33 were taken for Portuguese, and he would have changed over to that.</summary>
    [Fact]
    public void One_word_is_heard_in_the_language_that_he_usually_speaks()
    {
        var model = new Model().Says("unklang", "▁Não .", 0.96).Says("en", "▁No .", 0.92);
        Assert.Equal(("No.", ""), Hear(model));
        Assert.Equal(["unklang", "en"], model.Asked);
        // But when it is nonsense in that language, he has said something else.
        Assert.Equal("Obrigado.", Hear(new Model().Says("unklang", "▁Obrigado .", 0.98).Says("en", "▁Or ▁regard ▁who", 0.5)).Text);
    }

    [Fact]
    public void Of_two_texts_the_surer_one_counts_and_the_other_is_a_second_guess()
    {
        const string first = "Where am I using time?", second = "Where am I losing time?";
        var model = new Model().Says("unklang", "▁Where ▁am ▁I ▁using ▁time ?", 0.7).Says("en", "▁Where ▁am ▁I ▁losing ▁time ?", 0.8);
        Assert.Equal((second, first), Hear(model));
        Assert.Equal((first, second), Hear(model.Says("en", "▁Where ▁am ▁I ▁losing ▁time ?", 0.65)));
    }

    /// <summary>His app speaks English, and he asks in his own language.</summary>
    [Fact]
    public void What_it_writes_in_the_wrong_language_is_no_second_guess()
    {
        const string sentence = "▁Onde ▁eu ▁perco|▁freio ▁tempo ?";
        var model = new Model().Says("unklang", sentence, 0.8).Says("en", "▁On ▁the ▁way ▁to ▁ten", 0.5);
        Assert.Equal(("Onde eu perco tempo?", "Onde eu freio tempo?"), Hear(model));
    }

    [Fact]
    public void When_both_say_the_same_it_goes_back_to_where_it_hesitated()
    {
        const string sentence = "▁I ▁will ▁box ▁this ▁lamp|▁lap .";
        var model = new Model().Says("unklang", sentence, 0.7).Says("en", sentence, 0.7);
        Assert.Equal(("I will box this lamp.", "I will box this lap."), Hear(model));
        Assert.Equal(["unklang", "en", "unklang"], model.Asked);
    }

    [Fact]
    public void Another_mark_at_the_end_is_no_other_guess()
    {
        const string sentence = "▁I ▁will ▁box ▁this ▁lap .|?";
        Assert.Equal(("I will box this lap.", ""), Hear(new Model().Says("unklang", sentence, 0.7).Says("en", sentence, 0.7)));
    }

    [Fact]
    public void A_letter_that_is_in_no_piece_comes_in_bytes() =>
        Assert.Equal(("Minha posição agora", ""), Hear(new Model().Says("unklang", "▁Minha ▁posi <0xC3> <0xA7> <0xC3> <0xA3> o ▁agora")));

    /// <summary>Ten pieces for each second and some more: nobody speaks faster.</summary>
    [Fact]
    public void One_that_goes_round_in_circles_is_stopped() =>
        Assert.Equal(18, Hear(new Model().Says("unklang", string.Join(' ', Enumerable.Repeat("▁lap", 5000)))).Text.Split(' ').Length);

    private static (string Text, string Other) Hear(Model model)
    {
        var (text, likely, other) = new WordWriter(model, model.Vocabulary).Hear(new float[LocalEars.Rate], "en");
        Assert.All(likely, one => Assert.InRange(one, 0, 1));
        return (text, other);
    }

    /// <summary>Says one sentence for every language, piece by piece.</summary>
    private sealed class Model : IHearingModel
    {
        private const string End = "<|endoftext|>", Last = "<|verbatim|>";
        private readonly Dictionary<string, (string[] Sentence, double Sure)> _says = [];
        private readonly List<string> _pieces = [End, "▁", "<|startofcontext|>", "<|startoftranscript|>", "<|pnc|>", Last, "<|unklang|>", "<|en|>"];
        private readonly List<long> _written = [];

        /// <summary>In which language it was asked, every time.</summary>
        public List<string> Asked { get; } = [];
        public IEnumerable<string> Vocabulary => _pieces.Select((piece, number) => $"{piece} {number}");

        /// <param name="sentence">"▁lamp|▁lap": the second piece nearly takes the place of the first one.</param>
        /// <param name="sure">Of every piece. What it takes for possible beside it is the same word with a comma.</param>
        public Model Says(string language, string sentence, double sure = 0.99)
        {
            _says[language] = (sentence.Split(' '), sure);
            _pieces.AddRange(sentence.Split(' ', '|').SelectMany(piece => new[] { piece, piece + "," }).Append(End + ",").Except(_pieces).ToList());
            return this;
        }

        public void Listen(ReadOnlySpan<float> picture, int steps) => Assert.Equal(SoundPicture.Bands * steps, picture.Length);

        public ReadOnlySpan<float> Write(ReadOnlySpan<long> pieces, bool afresh)
        {
            if (afresh) _written.Clear();
            _written.AddRange(pieces);
            var language = _written.IndexOf(_pieces.IndexOf(Last)) + 1;
            var name = _pieces[(int)_written[language]].Trim('<', '|', '>');
            if (afresh) Asked.Add(name);
            var (sentence, sure) = _says[name];
            var at = _written.Count - language - 1;
            string[] next = at < sentence.Length ? sentence[at].Split('|') : [End];
            var share = next.Length > 1 ? 0.51 : sure;
            var values = new float[_pieces.Count];
            values[_pieces.IndexOf(next[0])] = 20;
            values[_pieces.IndexOf(next.Length > 1 ? next[1] : next[0] + ",")] = 20 - (float)Math.Log(share / (1 - share));
            return values;
        }
    }
}
