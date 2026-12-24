using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;

namespace Wsr.Core.Race;

/// <summary>A corner: lap fractions, and degrees positive to the left.</summary>
/// <param name="Braking">This and what follows is how the last car took it: a start value for the next one.</param>
internal sealed record KeptCorner(float Start, float Tightest, float End, float Degrees, float Braking, float Apex, float ApexSpeed, float Exit, bool Slows);

/// <summary>The driver's own name for a place.</summary>
internal sealed record KeptName(float Place, string Name);

/// <summary>What is known about a track, the same for every car.</summary>
/// <param name="Laps">Clean laps the corners rest on. Once there are enough they are never touched again: a corner keeps its number for years.</param>
/// <param name="Shape">All x of the outline, then all y; or empty.</param>
/// <param name="PitLines">Between which places the pit lane begins, and between which it ends.</param>
internal sealed record TrackDocument(float Length, int Laps, IReadOnlyList<KeptCorner> Corners, IReadOnlyList<KeptName> Names, IReadOnlyList<float> Shape, float[] PitLines)
    : KnowledgeDocument;

/// <summary>A normal lap of one car, see <see cref="TrackLap"/>.</summary>
internal sealed record TrackPaceDocument(float[] Seconds, byte[] Work) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(TrackDocument))]
[JsonSerializable(typeof(TrackPaceDocument))]
internal sealed partial class TrackJson : JsonSerializerContext;
