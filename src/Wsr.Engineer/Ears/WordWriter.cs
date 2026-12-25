using System.Buffers;
using System.Text;

namespace Wsr.Engineer.Ears;

/// <summary>The two halves of the model behind the better ears: one listens, the other writes.</summary>
public interface IHearingModel
{
    /// <summary>Listens to a whole sound. What was written before belongs to another one.</summary>
    /// <param name="picture">From <see cref="SoundPicture"/>.</param>
    void Listen(ReadOnlySpan<float> picture, int steps);

    /// <summary>Goes on writing with these pieces.</summary>
    /// <param name="afresh">What was written of this sound so far does not count any more.</param>
    /// <returns>For every piece there is how well it would come next. The higher, the better. Only valid until the next call.</returns>
    ReadOnlySpan<float> Write(ReadOnlySpan<long> pieces, bool afresh);
}

/// <summary>
/// Turns a sound into words with such a model: it writes piece by piece, and always the likeliest one. Which language it is, it finds by itself, because he may change over at any
/// time. One or two words do not tell that, an English "no" became "Não": then, and when it is not sure of a sentence, it writes once more in the language that he usually speaks.
/// The surer text counts, and the other one is a second guess. Where both are the same, that is found where it hesitated most.
/// </summary>
public sealed class WordWriter : IRecogniser
{
    private const string End = "<|endoftext|>", AnyLanguage = "<|unklang|>";
    /// <summary>What the model wants to see first: that somebody speaks, and that it shall write down every word with its marks. The language follows.</summary>
    private static readonly string[] Beginning = ["\u2581", "<|startofcontext|>", "<|startoftranscript|>", "<|pnc|>", "<|verbatim|>"];
    /// <summary>Nobody speaks faster than so many pieces in a second. A model that goes round in circles does.</summary>
    private const int MostPerSecond = 10, Spare = 8;
    /// <summary>As sure as this, and one time is enough. As much less sure as this may be the text of a few words in his usual language, and a second guess: with the wrong language
    /// it writes nonsense.</summary>
    private const float Sure = 0.9f, Worth = 0.8f;
    /// <summary>Words that do not tell the language.</summary>
    private const int Few = 2;
    private readonly IHearingModel _model;
    private readonly string[] _pieces;
    private readonly Dictionary<string, int> _numbers;
    private readonly long[] _beginning;
    private readonly int _end;

    /// <param name="vocabulary">In each line a piece, a space and its number.</param>
    public WordWriter(IHearingModel model, IEnumerable<string> vocabulary)
    {
        _model = model;
        _numbers = vocabulary.Select(line => (Line: line, Cut: line.LastIndexOf(' '))).ToDictionary(line => line.Line[..line.Cut], line => int.Parse(line.Line.AsSpan(line.Cut + 1)));
        _pieces = new string[_numbers.Values.Max() + 1];
        foreach (var (piece, number) in _numbers) _pieces[number] = piece;
        (_beginning, _end) = ([.. Beginning.Select(piece => (long)_numbers[piece])], _numbers[End]);
    }

    public (string Text, float[] Likely, string Other) Hear(ReadOnlySpan<float> sound, string language)
    {
        _model.Listen(SoundPicture.Of(sound, out var steps), steps);
        var most = Spare + (sound.Length * MostPerSecond / LocalEars.Rate);
        var best = Write(AnyLanguage, [], most);
        var isShort = best.Text.Split(' ').Length <= Few;
        if (best.Certainty >= Sure && !isShort) return (best.Text, best.Likely, "");
        var other = Write($"<|{language}|>", [], most);
        if (other.Certainty > best.Certainty * (isShort ? Worth : 1)) (best, other) = (other, best);
        if (best.Certainty >= Sure) return (best.Text, best.Likely, "");
        if (IsAlike(other.Text, best.Text) || other.Certainty < best.Certainty * Worth) other = best.Doubt is var (at, instead) ? Write(best.Language, [.. best.Pieces.Take(at), instead], most) : best;
        return (best.Text, best.Likely, IsAlike(other.Text, best.Text) ? "" : other.Text);
    }

    /// <summary>One more full stop or a capital letter is no other guess.</summary>
    private static bool IsAlike(string one, string other) => Letters(one).SequenceEqual(Letters(other));

    private static IEnumerable<char> Letters(string text) => text.StartsWith("<|", StringComparison.Ordinal) ? [] : text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant);

    /// <param name="Doubt">Where another piece was nearly as good, and which one. Null = nowhere.</param>
    private sealed record Written(string Language, string Text, IReadOnlyList<int> Pieces, float[] Likely, (int At, int Instead)? Doubt)
    {
        public float Certainty { get; } = Noise.CertaintyOf(Likely);
    }

    /// <param name="before">How it has to begin.</param>
    private Written Write(string language, IReadOnlyList<int> before, int most)
    {
        var (pieces, likely, doubt, lead) = (new List<int>(before), new List<float>(), ((int, int)?)null, double.PositiveInfinity);
        long[] next = [.. _beginning, _numbers[language], .. before.Select(piece => (long)piece)];
        for (var isFirst = true; pieces.Count < most && !pieces.Contains(_end); isFirst = false)
        {
            var values = _model.Write(next, isFirst);
            var (best, second) = values[0] >= values[1] ? (0, 1) : (1, 0);
            for (var i = 2; i < values.Length; i++)
            {
                if (values[i] > values[best]) (best, second) = (i, best);
                else if (values[i] > values[second]) second = i;
            }
            var all = 0.0;
            foreach (var value in values) all += Math.Exp(value - values[best]);
            if (values[best] - values[second] < lead && !IsAlike(_pieces[best], _pieces[second])) (doubt, lead) = ((pieces.Count, second), values[best] - values[second]);
            likely.Add((float)(1 / all));
            pieces.Add(best);
            next = [best];
        }
        return new Written(language, TextOf(pieces), pieces, [.. likely], doubt);
    }

    /// <summary>A letter that is in no piece comes as its bytes, "&lt;0xC3>", one after the other.</summary>
    private string TextOf(List<int> pieces)
    {
        var bytes = new ArrayBufferWriter<byte>();
        foreach (var number in pieces)
        {
            var piece = _pieces[number];
            if (piece is ['<', '0', 'x', var high, var low, '>']) bytes.Write([Convert.ToByte($"{high}{low}", 16)]);
            else if (!piece.StartsWith("<|", StringComparison.Ordinal)) bytes.Write(Encoding.UTF8.GetBytes(piece.Replace('\u2581', ' ')));
        }
        return Encoding.UTF8.GetString(bytes.WrittenSpan).Trim();
    }
}
