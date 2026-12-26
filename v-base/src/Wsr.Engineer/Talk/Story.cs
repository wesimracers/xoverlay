using System.Text;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Talk;

/// <summary>
/// What was said in this session, as the brains get it. It grows at its end only: then the services find its beginning in their
/// memory and answer sooner. When it gets long, a new one begins from a summary.
/// </summary>
internal sealed class Story
{
    /// <summary>In letters. About twenty questions, far below what the services call long and charge for.</summary>
    private const int Long = 80_000;
    private const int MostForVoice = 5_000, Kept = 10;
    private readonly List<BrainItem> _items = [];
    private readonly List<(bool Driver, string Text)> _lines = [];
    private bool? _driving;
    private int _length;

    /// <summary>Made by chance, so that the services recognise this conversation and no other.</summary>
    public string Key { get; } = Guid.NewGuid().ToString("N");

    public IReadOnlyList<BrainItem> Items => [.. _items];

    public bool IsLong => _length > Long;

    /// <param name="picture">Null when the question was answered without a brain.</param>
    public void Asked(string question, string? picture = null, bool driving = false)
    {
        if (picture is not null)
        {
            Add(new RaceFacts(picture));
            if (_driving != driving) Add(new OperatorNote(driving ? Rules.Driving : Rules.Standing));
            _driving = driving;
        }
        Add(new DriverSaid(question));
        _lines.Add((true, question));
    }

    /// <summary>An answer of a brain, or a round of look-ups with all its results: together or not at all.</summary>
    public void Add(params IEnumerable<BrainItem> items)
    {
        foreach (var item in items)
        {
            _items.Add(item);
            _length += item switch
            {
                RaceFacts facts => facts.Json.Length, ToolAnswered answer => answer.ResultJson.Length, DriverSaid said => said.Text.Length, EngineerSaid said => said.Text.Length,
                BrainTurn turn => turn.Text.Length + turn.Calls.Sum(call => call.ArgumentsJson.Length), _ => 100,
            };
        }
    }

    /// <summary>Forgets the last question with everything around it: the service does not want to answer it, and would refuse all later ones for it.</summary>
    public void TakeBack()
    {
        var from = _items.FindLastIndex(item => item is DriverSaid);
        while (from > 0 && _items[from - 1] is RaceFacts or OperatorNote) from--;
        if (from >= 0) _items.RemoveRange(from, _items.Count - from);
        _driving = null;
    }

    /// <summary>The driver has heard this.</summary>
    /// <param name="known">The brain knows: it was its own answer.</param>
    public void Said(string text, bool known)
    {
        if (text.Length == 0) return;
        _lines.Add((false, text));
        if (!known) Add(new EngineerSaid(text));
    }

    /// <summary>He has heard something about a lap that is not his to pass on. The brain only learns that there was something, or it would not know what he speaks of next.</summary>
    public void SaidHere()
    {
        _lines.Add((false, "(something about his target lap)"));
        Add(new OperatorNote("The app has just told him something about his target lap. That lap belongs to somebody else, so you do not get to see it."));
    }

    /// <summary>The driver has pressed the button before the end.</summary>
    /// <param name="heard">May hold names, so it is data and no note of ours.</param>
    public void CutOff(string heard) => Add(Data(("you_were_interrupted_he_heard_only", heard)));

    /// <summary>For the voice: it only has to know the names and the last few turns. The newest comes first, because the end may be cut.</summary>
    public string ForVoice()
    {
        var text = new StringBuilder();
        for (var i = _lines.Count - 1; i >= 0 && text.Length < MostForVoice; i--) text.Append(_lines[i].Driver ? "Before that the driver said: " : "Before that you said: ").AppendLine(_lines[i].Text);
        return text.ToString();
    }

    /// <summary>Everything that was said, without the pictures of the race.</summary>
    public string Dialogue => string.Join('\n', _lines.Select(line => $"{(line.Driver ? "Driver" : "Engineer")}: {line.Text}"));

    /// <summary>A new story from a summary, or without one when nobody could write it, and the last few turns as they were.</summary>
    public Story Shortened(string summary)
    {
        var shorter = new Story();
        if (summary.Length > 0) shorter.Add(Data(("earlier_in_this_session", summary)));
        foreach (var (driver, text) in _lines.TakeLast(Kept))
            if (driver) shorter.Asked(text);
            else shorter.Said(text, known: false);
        return shorter;
    }

    /// <summary>Texts as data: names of other people may be in them.</summary>
    public static RaceFacts Data(params (string Name, string Text)[] texts) => new(Encoding.UTF8.GetString(AiJson.Write(json =>
    {
        json.WriteStartObject();
        foreach (var (name, text) in texts) json.WriteString(name, text);
        json.WriteEndObject();
    }).Span));
}
