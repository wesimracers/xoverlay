using System.Text.Json.Serialization;
using Wsr.Core.Doctor;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Talk;

public enum Fate : byte { Waits, Speaks, Said, CutOff, HeldBack }

/// <summary>What a remark says will happen, in numbers of its kind, and how many seconds it takes until everybody can see whether it did.</summary>
internal readonly record struct Forecast(double Due, float Low = float.NaN, float High = float.NaN);

/// <param name="Off">By how much it missed, in the driver's words: "2 laps too early".</param>
/// <param name="Miss">The same as a multiple of what would still have been right.</param>
internal readonly record struct Verdict(bool Right, string Off = "", float Miss = 0)
{
    public static implicit operator Verdict(bool right) => new(right);
}

/// <summary>One thing he had to say, from the reason to speak until the verdict whether it was right.</summary>
public sealed class Remark
{
    /// <summary>What it is about, the word of <see cref="Core.Settings.EngineerSettings.SilentKinds"/>: "last-chances".</summary>
    public required string Kind { get; init; }
    /// <summary>The fixed call, as in Words/Data.</summary>
    public required string Call { get; init; }
    /// <summary>Our steady clock when the reason arose, and the lap of the car then.</summary>
    public required double Clock { get; init; }
    public int Lap { get; init; }
    /// <summary>What the driver heard. For what was held back what he would have heard, empty when it never came to a sentence.</summary>
    public string Text { get; internal set; } = "";
    public Fate Fate { get; internal set; }
    /// <summary>Why it was held back or cut off, in a few plain words.</summary>
    public string Why { get; internal set; } = "";
    /// <summary>Has it come true? Null as long as nobody can tell, and for what is no forecast.</summary>
    public bool? Right { get; internal set; }
    /// <summary>By how much a wrong forecast missed, in the driver's words, and as a multiple of what would still have been right.</summary>
    public string Off { get; internal set; } = "";
    public float Miss { get; internal set; }

    /// <summary>What the strategist went by when this was said, null when it is no advice of his.</summary>
    internal byte[]? Reasons { get; set; }
    internal CallSubject Subject { get; init; }
    /// <summary>0 cannot wait, 1 answers, 2 is over soon, 3 is useful, 4 is nice.</summary>
    internal int Urgency { get; init; }
    /// <summary>On our clock: afterwards it is old news. And for what cannot wait: the last moment to begin.</summary>
    internal double Until { get; set; }
    internal double Latest { get; set; } = double.PositiveInfinity;
    /// <summary>A plainer call for the case that a fact is missing.</summary>
    internal string OrElse { get; init; } = "";
    /// <summary>The sentence as it was made last, how long it takes, and the clock before which there is no use in making it again.</summary>
    internal Call? Made { get; set; }
    internal float Needs { get; set; } = 1.5f;
    internal double NotBefore { get; set; }
    /// <summary>It was cut off once and is said again in its short form, or its reason is gone: when it is cut off now, that was it.</summary>
    internal bool Again { get; set; }
    internal Forecast? Forecast { get; init; }
    /// <summary>Seconds on the clock of the race: until then nobody looks for shorter words again.</summary>
    internal double NotShorterBefore { get; set; }
    /// <summary>Lap fraction where he begins to brake: it is said shortly before he is there, and is over by then. NaN = anywhere.</summary>
    internal float Before { get; init; } = float.NaN;
}

/// <summary>How often the forecasts of one call were right.</summary>
public sealed record CallScore(float Checked, float Right, bool Silent);

/// <param name="Calls">By their name in Words/Data.</param>
/// <param name="SwitchedOff">In how many sessions the driver has switched off a kind of remark.</param>
public sealed record CallScores(Dictionary<string, CallScore> Calls, Dictionary<string, int> SwitchedOff) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(CallScores))]
internal sealed partial class CallJson : JsonSerializerContext;

/// <summary>
/// Everything he has said or held back, and whether it came true. A forecast that is often wrong falls silent and goes on without words
/// until it is right often enough again: below about 70% a warning is worse than none.
/// </summary>
public sealed class CallLog
{
    /// <summary>Checked forecasts it takes for a verdict, and how many count: the older ones fade.</summary>
    private const float Enough = 10, Newest = 30;
    private const float Poor = 0.70f, Good = 0.75f;
    /// <summary>A day of racing gives a few hundred.</summary>
    private const int Most = 2000;
    private readonly List<Remark> _all = new(256);
    private readonly List<(Notice Notice, Remark Remark)> _open = new(32);
    private CallScores _scores = new([], []);
    private Sim _sim;
    private bool _changed, _compared;

    /// <summary>Of this session, oldest first. On the race thread.</summary>
    public IReadOnlyList<Remark> All => _all;

    /// <summary>What the switch "Debug" keeps.</summary>
    public DebugBook Book { get; set; } = DebugBook.None;

    /// <summary>It was not said, or not to its end: into the debug book. What was said is written there by the one who says it.</summary>
    internal void Keep(Remark remark, double now)
    {
        if (Book.IsOn && remark.Fate is Fate.HeldBack or Fate.CutOff)
            Book.Say(remark.Fate == Fate.HeldBack ? "HELD BACK" : "CUT OFF", remark.Text.Length > 0 ? remark.Text : "(it never came to a sentence)", $"{remark.Why}, after {now - remark.Clock:0} s; {remark.Call}");
    }

    internal void Begin(RaceState race)
    {
        _all.Clear();
        _open.Clear();
        if (_sim == race.Frame.Sim) return;
        _sim = race.Frame.Sim;
        _scores = race.Knowledge.Load(KeyOf(_sim), CallJson.Default.CallScores) ?? new([], []);
        // The store keeps what it has given out: work on a copy.
        _scores = _scores with { Calls = new(_scores.Calls), SwitchedOff = new(_scores.SwitchedOff) };
        _changed = _compared = false;
    }

    private void Store(RaceState race)
    {
        _changed = false;
        race.Knowledge.Save(KeyOf(_sim), new CallScores(new(_scores.Calls), new(_scores.SwitchedOff)) { GameBuild = race.Info.GameBuild }, CallJson.Default.CallScores);
    }

    private static KnowledgeKey KeyOf(Sim sim) => new("calls", sim);

    internal void Add(Notice notice, Remark remark)
    {
        if (_all.Count == Most) _all.RemoveAt(0);
        _all.Add(remark);
        if (remark.Forecast is not null) _open.Add((notice, remark));
    }

    internal void Remove(Remark remark)
    {
        _all.Remove(remark);
        _open.RemoveAll(open => ReferenceEquals(open.Remark, remark));
    }

    /// <summary>For the page after the race: what he has said, and what he kept to himself and why.</summary>
    public IReadOnlyList<CallNote> ForReview() =>
        [.. _all.Where(remark => remark is { Fate: Fate.Said or Fate.CutOff or Fate.HeldBack, Text.Length: > 0 }).Select(remark => new CallNote(remark.Lap, remark.Text, remark.Fate == Fate.HeldBack ? remark.Why : "", remark.Right, remark.Off, remark.Miss) { Reasons = remark.Reasons })];

    /// <summary>Its forecasts are too often wrong to be said, or it still has to show that they are right.</summary>
    internal bool IsSilent(Remark remark, bool startsSilent) => _scores.Calls.TryGetValue(remark.Call, out var score) && score.Checked >= Enough ? score.Silent : startsSilent;

    /// <summary>The driver does not want to hear of it. True when he has said so in two sessions: then it stays off.</summary>
    internal bool SwitchOff(string kind)
    {
        var times = _scores.SwitchedOff.GetValueOrDefault(kind) + 1;
        _changed = true;
        if (times < 2) _scores.SwitchedOff[kind] = times;
        else _scores.SwitchedOff.Remove(kind);
        return times >= 2;
    }

    /// <summary>Which forecasts have come true, and which have not. Once per second; what is new is kept at once.</summary>
    internal void Judge(RaceState race)
    {
        if (!_compared && race.Info.GameBuild.Length > 0) CompareVersions(race.Info.GameBuild);
        for (var i = _open.Count - 1; i >= 0; i--)
        {
            var (notice, remark) = _open[i];
            Verdict? verdict = null;
            try
            {
                verdict = notice.Judge(race, remark);
            }
            catch (Exception error)
            {
                Core.Util.Log.Error($"director, {notice.Kind}", error);
                _open.RemoveAt(i);
                continue;
            }
            if (verdict is null && race.Now < remark.Clock + remark.Forecast!.Value.Due) continue;
            _open.RemoveAt(i);
            if (verdict is not { } known) continue;
            (remark.Right, remark.Off, remark.Miss) = (known.Right, known.Off, known.Miss);
            if (Book.IsOn && remark.Fate == Fate.Said) Book.Say(known.Right ? "CAME TRUE" : "WAS WRONG", remark.Text, $"{(known.Off.Length > 0 ? $"{known.Off}, " : "")}said on lap {remark.Lap}; {remark.Call}");
            Count(remark.Call, known.Right);
        }
        if (_changed) Store(race);
    }

    internal void Count(string call, bool right)
    {
        var (all, good, silent) = _scores.Calls.GetValueOrDefault(call) ?? new(0, 0, false);
        var fade = all >= Newest ? (Newest - 1) / Newest : 1;
        (all, good) = ((all * fade) + 1, (good * fade) + (right ? 1 : 0));
        if (all >= Enough) silent = good / all < (silent ? Good : Poor);
        _scores.Calls[call] = new CallScore(all, good, silent);
        _changed = true;
    }

    /// <summary>A new version of the game changes what cars, tyres and traffic do: what was seen before counts half.</summary>
    private void CompareVersions(string build)
    {
        _compared = true;
        if (_scores.GameBuild.Length == 0 || _scores.GameBuild == build) return;
        foreach (var (call, score) in _scores.Calls.ToArray()) _scores.Calls[call] = score with { Checked = score.Checked / 2, Right = score.Right / 2 };
        _scores = _scores with { GameBuild = build };
    }
}
