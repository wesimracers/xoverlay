using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;

namespace Wsr.Core.Race;

/// <summary>A corner: lap fractions, and degrees positive to the left.</summary>
/// <param name="Braking">This and what follows is how the last car took it: a start value for the next one.</param>
internal sealed record KeptCorner(float Start, float Tightest, float End, float Degrees, float Braking, float Apex, float ApexSpeed, float Exit, bool Slows);

/// <summary>What is known about a track, the same for every car.</summary>
/// <param name="Laps">Clean laps the corners rest on. Once there are enough they are never touched again: a corner keeps its number for years.</param>
/// <param name="Shape">All x of the outline, then all y; or empty.</param>
/// <param name="PitLines">Between which places the pit lane begins, and between which it ends.</param>
internal sealed record TrackDocument(float Length, int Laps, IReadOnlyList<KeptCorner> Corners, IReadOnlyList<float> Shape, float[] PitLines) : KnowledgeDocument;

/// <summary>Other layouts that the game calls by the same name, see <see cref="TrackModel"/>. The one of last time has a file of its own.</summary>
internal sealed record LayoutsDocument(IReadOnlyList<TrackDocument> Others) : KnowledgeDocument;

/// <summary>A normal lap of one car, see <see cref="TrackLap"/>.</summary>
internal sealed record TrackPaceDocument(float[] Seconds, byte[] Work) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(TrackDocument))]
[JsonSerializable(typeof(TrackPaceDocument))]
[JsonSerializable(typeof(LayoutsDocument))]
[JsonSerializable(typeof(CornerNamesDocument))]
internal sealed partial class TrackJson : JsonSerializerContext;
