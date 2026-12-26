using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;

namespace Wsr.Core.Race;

/// <summary>What was measured about one car, wherever it was driven.</summary>
/// <param name="SlowTurns">For the calibration, driven with the steering set like this.</param>
/// <param name="RearSlip">See <see cref="LapReview.RearSlip"/>.</param>
/// <param name="DryCount">Readings and forces of the tyre curve, see <see cref="DrivingTyreCurve"/>.</param>
internal sealed record SlipDocument(IReadOnlyList<SlowTurn> SlowTurns, string Steering, int[] RearSlip, float[] DryCount, float[] DryForce, float[] WetCount, float[] WetForce) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(SlipDocument))]
internal sealed partial class DrivingJson : JsonSerializerContext;
