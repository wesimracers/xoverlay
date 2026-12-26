using System.Text;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Talk;

/// <summary>
/// What was said in this session, word for word, by the driver and by his engineer. The AI gets all of it with every question, and the race only as it is now:
/// old pictures would cost more than everything else and confuse. It grows at its end, so the services find its beginning in their memory and answer sooner.
/// </summary>
internal sealed class Story
{
    /// <summary>In letters: hours of talk, for less than a tenth of a cent with each question. When it gets longer its oldest third goes.</summary>
    private const int Long = 24_000;
    private const int MostForVoice = 5_000;
    private readonly List<BrainItem> _items = [];
    private readonly List<(bool Driver, string Text)> _lines = [];
    private int _length;

    /// <summary>Made by chance, so that the services recognise this conversation and no other.</summary>
    public string Key { get; } = Guid.NewGuid().ToString("N");

    public IReadOnlyList<BrainItem> Items => [.. _items];

    public void Asked(string question)
    {
        Add(new DriverSaid(question));
        _lines.Add((true, question));
    }

    public void Add(BrainItem item)
    {
        _items.Add(item);
        _length += LengthOf(item);
        if (_length <= Long) return;
        while (_length > Long * 2 / 3)
        {
            _length -= LengthOf(_items[0]);
            _items.RemoveAt(0);
        }

        static int LengthOf(BrainItem item) => item switch { RaceFacts facts => facts.Json.Length, DriverSaid said => said.Text.Length, EngineerSaid said => said.Text.Length, _ => 0 };
    }

    /// <summary>Forgets the last question: the service does not want to answer it, and would refuse all later ones for it.</summary>
    public void TakeBack()
    {
        if (_items.FindLastIndex(item => item is DriverSaid) is >= 0 and var from) _items.RemoveRange(from, _items.Count - from);
    }

    /// <summary>The driver has heard this.</summary>
    /// <param name="known">It stands there already: it was the answer of the AI.</param>
    public void Said(string text, bool known)
    {
        if (text.Length == 0) return;
        _lines.Add((false, text));
        if (!known) Add(new EngineerSaid(text));
    }

    /// <summary>He has heard something about a lap that is not his to pass on. The AI only learns that there was something, or it would not know what he speaks of next.</summary>
    public void SaidHere()
    {
        _lines.Add((false, "(something about his target lap)"));
        Add(Data(("the_app_has_told_him", "something about his target lap. That lap belongs to somebody else, so you do not get to see it.")));
    }

    /// <summary>The driver has pressed the button before the end.</summary>
    /// <param name="heard">May hold names, so it is data.</param>
    public void CutOff(string heard) => Add(Data(("you_were_interrupted_he_heard_only", heard)));

    /// <summary>For the voice: it only has to know the names and the last few turns. The newest comes first, because the end may be cut.</summary>
    public string ForVoice()
    {
        var text = new StringBuilder();
        for (var i = _lines.Count - 1; i >= 0 && text.Length < MostForVoice; i--) text.Append(_lines[i].Driver ? "Before that the driver said: " : "Before that you said: ").AppendLine(_lines[i].Text);
        return text.ToString();
    }

    /// <summary>Texts as data: names of other people may be in them.</summary>
    public static RaceFacts Data(params (string Name, string Text)[] texts) => new(Encoding.UTF8.GetString(AiJson.Write(json =>
    {
        json.WriteStartObject();
        foreach (var (name, text) in texts) json.WriteString(name, text);
        json.WriteEndObject();
    }).Span));
}
