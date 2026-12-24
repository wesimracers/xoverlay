using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;

namespace Wsr.Core.Setup;

/// <summary>How often the driver's feeling and the numbers said the same, for one phase of the corner.</summary>
public sealed record FeelingScore(FeelingPhase Phase, int Right, int Asked)
{
    /// <summary>Worth telling the driver, "your feeling on entry was right 8 of 10 times".</summary>
    public bool IsKnown => Asked >= 10;
}

/// <summary>What the numbers say about something the driver has said. It never says that he is wrong, only what was measured.</summary>
/// <param name="Agrees">Null when the numbers cannot tell.</param>
/// <param name="Here">What was measured where he meant it: degrees of understeer (below zero = oversteer) or seconds of sliding per lap.</param>
/// <param name="Usual">The same over all his runs with this car here.</param>
public sealed record FeelingCheck(FeelingNote Note, bool? Agrees, Measure About, float Here, float Usual);

internal sealed record FeelingDocument : KnowledgeDocument
{
    public IReadOnlyList<FeelingScore> Scores { get; init; } = [];
}

/// <summary>Puts what the driver feels beside what was measured, and learns how far his feeling can be trusted. Belongs to the worker.</summary>
internal sealed class FeelingBook(IKnowledge knowledge)
{
    /// <summary>Degrees and seconds that are more than chance.</summary>
    private const float BalanceApart = 0.1f, SlidesApart = 0.2f;
    private static readonly KnowledgeKey Key = new("feelings", Model.Sim.None);
    private IReadOnlyList<FeelingScore>? _scores;

    public IReadOnlyList<FeelingScore> Scores => _scores ??= knowledge.Load(Key, FeelingJson.Default.FeelingDocument)?.Scores ?? [];

    /// <summary>Reads them again, because the driver may have erased what was learned.</summary>
    public void Load() => _scores = null;

    /// <summary>What a complaint can be measured by, null when by nothing.</summary>
    public static Measure? MeasureOf(Feeling complaint) => complaint switch
    {
        Feeling.Understeer => Measure.Balance,
        Feeling.Oversteer or Feeling.Snappy or Feeling.NoTraction => Measure.SlideSeconds,
        _ => null,
    };

    /// <summary>"Better", "the same" or "worse" against the lap times. The answer counts only when the times point somewhere.</summary>
    public void Check(Feeling answer, FeelingPhase phase, Evidence found)
    {
        bool? right = found.Verdict switch
        {
            Verdict.TooEarly or Verdict.NotComparable => null,
            Verdict.NoRealDifference => answer == Feeling.Same,
            _ => answer == (found.Gain > 0 ? Feeling.Better : Feeling.Worse),
        };
        if (right is { } known) Count(phase, known);
    }

    /// <summary>A complaint against what was measured in the same corner and phase, compared with the driver's other runs.</summary>
    public FeelingCheck Check(FeelingNote note, TestRun run, IReadOnlyList<TestRun> all, bool count)
    {
        if (MeasureOf(note.Feeling) is not { } about) return new FeelingCheck(note, null, Measure.LapTime, float.NaN, float.NaN);
        var (here, usual) = ((float)Judge.MeanOf([run], about, note.Phase, note.Corner), (float)Judge.MeanOf(all, about, note.Phase, note.Corner));
        var more = here - usual;
        bool? agrees = about == Measure.Balance ? more > BalanceApart || here > 1 ? true : more < -BalanceApart ? false : null : more > SlidesApart ? true : more < -SlidesApart || here < 0.05f ? false : null;
        if (count && agrees is { } known) Count(note.Phase, known);
        return new FeelingCheck(note, agrees, about, here, usual);
    }

    private void Count(FeelingPhase phase, bool right)
    {
        var known = Scores.FirstOrDefault(score => score.Phase == phase) ?? new FeelingScore(phase, 0, 0);
        _scores = [.. Scores.Where(score => score.Phase != phase), known with { Asked = known.Asked + 1, Right = known.Right + (right ? 1 : 0) }];
        knowledge.Save(Key, new FeelingDocument { Scores = _scores }, FeelingJson.Default.FeelingDocument);
    }
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, UseStringEnumConverter = true, IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(FeelingDocument))]
internal sealed partial class FeelingJson : JsonSerializerContext;
