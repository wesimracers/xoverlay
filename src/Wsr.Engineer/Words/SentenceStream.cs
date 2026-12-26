using System.Text;

namespace Wsr.Engineer.Words;

/// <summary>
/// Cuts the words of an AI into sentences while they arrive, so that the first can be checked and spoken before the last is written.
/// Never inside a {path}, a number or after "J.".
/// </summary>
public sealed class SentenceStream
{
    /// <summary>Shorter ones wait for the next: a voice sounds chopped when every "Copy." is a request of its own. The first one waits for nothing: the driver does.</summary>
    private const int Shortest = 25;
    private readonly StringBuilder _open = new();
    private bool _hasBegun;

    /// <summary>Takes the next words and returns the sentences that are complete now.</summary>
    public IReadOnlyList<string> Add(string words)
    {
        _open.Append(words);
        List<string> done = [];
        var inPath = false;
        var start = 0;
        for (var at = 0; at < _open.Length - 1; at++)
        {
            if (_open[at] is '{' or '}') inPath = _open[at] == '{';
            if (inPath || !(_open[at] == '\n' || (_open[at] is '.' or '!' or '?' or '\u2026' && char.IsWhiteSpace(_open[at + 1]) && !IsShortForm(at, start)))) continue;
            if (_hasBegun && at + 1 - start < Shortest) continue;
            Take(done, start, at + 1);
            (start, _hasBegun) = (at + 1, true);
        }
        _open.Remove(0, start);
        return done;
    }

    /// <summary>The rest, when the AI has finished; empty when there is none.</summary>
    public string End()
    {
        var rest = _open.ToString().Trim();
        _open.Clear();
        return rest;
    }

    private void Take(List<string> done, int from, int to)
    {
        var sentence = _open.ToString(from, to - from).Trim();
        if (sentence.Length > 0) done.Add(sentence);
    }

    /// <summary>"J." of a name, "vs.", "1." of a list.</summary>
    private bool IsShortForm(int dot, int start)
    {
        if (_open[dot] != '.') return false;
        var from = dot;
        while (from > start && char.IsLetterOrDigit(_open[from - 1])) from--;
        var word = _open.ToString(from, dot - from);
        // "No. 5" is a number, and "No. He's slower" an answer that shall be heard at once.
        if (word == "No") return dot + 2 < _open.Length && char.IsAsciiDigit(_open[dot + 2]);
        return (word.Length == 1 && char.IsUpper(word[0])) || word is "vs" or "approx" or "aprox" or "St" or "Dr" or "Mr"
            || (word.Length is 1 or 2 && word.All(char.IsAsciiDigit) && (from == start || _open[from - 1] == '\n'));
    }
}
