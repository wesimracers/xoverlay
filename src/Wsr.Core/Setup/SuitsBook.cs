using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Setup;

/// <summary>Which balance makes the driver quick and safe in a car. None is right for everybody, so his own comparisons are counted.</summary>
/// <param name="Less">How often the setup with less understeer was the better one for a race, mistakes included.</param>
/// <param name="More">The same for the one with more.</param>
public readonly record struct Suits(int Less, int More)
{
    public int Times => Math.Max(Less, More);
    public int Of => Less + More;
    public bool IsMore => More > Less;
    /// <summary>Worth a word: there are three comparisons, and two of three speak for the same.</summary>
    public bool IsKnown => Of >= 3 && Times * 3 >= Of * 2;
}

internal sealed record SuitsOnTrack(string Track, int Less, int More);

internal sealed record SuitsDocument : KnowledgeDocument
{
    public IReadOnlyList<SuitsOnTrack> Tracks { get; init; } = [];
}

/// <summary>Adds up over all tracks what the comparisons of setups say about the balance that suits him in one car. Belongs to the worker.</summary>
internal sealed class SuitsBook(IKnowledge knowledge)
{
    private KnowledgeKey _key;
    private IReadOnlyList<SuitsOnTrack> _tracks = [];

    public Suits Known => new(_tracks.Sum(track => track.Less), _tracks.Sum(track => track.More));

    /// <summary>Reads it, also again, because the driver may have erased what was learned.</summary>
    public void Load(Sim sim, string car)
    {
        _key = new KnowledgeKey("balance", sim, Car: car);
        _tracks = knowledge.Load(_key, SuitsJson.Default.SuitsDocument)?.Tracks ?? [];
    }

    /// <summary>What the comparisons on a track say now, in place of what they said before. Only where both the balance and the race are sure.</summary>
    public void Take(string track, IReadOnlyList<SetupResult> results)
    {
        var sure = results.Select(result => (Balance: Better(result.Balance.Verdict), Race: Better(result.Race.Verdict))).Where(sides => sides is { Balance: not null, Race: not null }).ToList();
        // The second one has less understeer and has won, or it has more and has lost.
        var less = sure.Count(sides => sides.Balance == sides.Race);
        SuitsOnTrack? now = sure.Count == 0 ? null : new(track, less, sure.Count - less);
        if (_tracks.FirstOrDefault(known => known.Track == track) == now) return;
        _tracks = [.. _tracks.Where(known => known.Track != track), .. now is null ? Array.Empty<SuitsOnTrack>() : [now]];
        knowledge.Save(_key, new SuitsDocument { Tracks = _tracks }, SuitsJson.Default.SuitsDocument);
    }

    /// <summary>Null as long as it is not at least likely.</summary>
    private static bool? Better(Verdict verdict) => verdict switch
    {
        Verdict.LikelyBetter or Verdict.ProvenBetter => true,
        Verdict.LikelyWorse or Verdict.ProvenWorse => false,
        _ => null,
    };
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, UseStringEnumConverter = true, IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(SuitsDocument))]
internal sealed partial class SuitsJson : JsonSerializerContext;
