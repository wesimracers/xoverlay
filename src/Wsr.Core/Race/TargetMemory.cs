using System.Buffers.Binary;
using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// The driver's own best lap on a track in a car, everything of it. Packed, because the knowledge of all cars and tracks stays in
/// memory: for every step eight bytes.
/// </summary>
/// <param name="Steps">Time to the next step in twentieths of a millisecond (two bytes), speed in cm/s (two), throttle, brake, gear.</param>
internal sealed record OwnLapDocument(float Length, byte[] Steps) : KnowledgeDocument
{
    private const int Bytes = 7;
    private const double Tick = 0.00005;

    /// <summary>See <see cref="TargetLap.Turns"/>.</summary>
    public byte[] Turns { get; init; } = [];

    public static KnowledgeKey KeyOf(Sim sim, string track, string car) => new("own-lap", sim, track, car);

    private float Time
    {
        get
        {
            var ticks = 0L;
            for (var at = 0; at + Bytes <= Steps.Length; at += Bytes) ticks += BinaryPrimitives.ReadUInt16LittleEndian(Steps.AsSpan(at));
            return (float)(ticks * Tick);
        }
    }

    /// <summary>
    /// Stores a lap unless there is a better one. Within one season of the game the faster one counts, else the newer one: with
    /// another season the car is another one, too. Where nobody knows the version it counts as the same.
    /// </summary>
    public static void Keep(IKnowledge known, KnowledgeKey key, OwnLapDocument lap)
    {
        if (known.Load(key, TargetJson.Default.OwnLapDocument) is { } before && MathF.Abs(before.Length - lap.Length) < TargetLap.SameLength * lap.Length)
        {
            var isSameSeason = before.GameBuild.Length == 0 || lap.GameBuild.Length == 0 || !GameUpdate.Between(key.Sim, before.GameBuild, lap.GameBuild);
            if (isSameSeason ? before.Time <= lap.Time : GameUpdate.IsLater(key.Sim, before.GameBuild, lap.GameBuild)) return;
        }
        known.Save(key, lap, TargetJson.Default.OwnLapDocument);
    }

    public static OwnLapDocument Pack(TargetLap lap)
    {
        var packed = new byte[(lap.Steps + 1) * Bytes];
        long before = 0;
        for (var i = 0; i <= lap.Steps; i++)
        {
            // From the time since the line, so that what is rounded away does not add up.
            var next = (long)Math.Round(lap.Seconds[Math.Min(i + 1, lap.Steps)] / Tick);
            var step = packed.AsSpan(i * Bytes, Bytes);
            BinaryPrimitives.WriteUInt16LittleEndian(step, (ushort)Math.Clamp(next - before, 0, ushort.MaxValue));
            BinaryPrimitives.WriteUInt16LittleEndian(step[2..], (ushort)Math.Clamp(lap.Speed[i] * 100, 0, ushort.MaxValue));
            (step[4], step[5], step[6], before) = (lap.Throttle[i], lap.Brake[i], (byte)Math.Max((sbyte)0, lap.Gear[i]), next);
        }
        return new OwnLapDocument(lap.Length, packed) { Turns = [.. lap.Turns.Select(turn => (byte)turn)] };
    }

    /// <summary>Null when somebody has cut the file.</summary>
    public TargetLap? Unpack(TargetSource source = TargetSource.OwnBest, bool bought = false)
    {
        var steps = (Steps.Length / Bytes) - 1;
        if (steps < 1 || Steps.Length % Bytes != 0) return null;
        var (seconds, speed, throttle, brake, gear) = (new float[steps + 1], new float[steps + 1], new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1]);
        long since = 0;
        for (var i = 0; i <= steps; i++)
        {
            var step = Steps.AsSpan(i * Bytes, Bytes);
            seconds[i] = (float)(since * Tick);
            since += BinaryPrimitives.ReadUInt16LittleEndian(step);
            (speed[i], throttle[i], brake[i], gear[i]) = (BinaryPrimitives.ReadUInt16LittleEndian(step[2..]) / 100f, step[4], step[5], (sbyte)step[6]);
        }
        return seconds[^1] > 5 ? new TargetLap(Length, seconds, throttle, brake, gear) { Speed = speed, Turns = Turns.Length == steps + 1 ? [.. Turns.Select(turn => (sbyte)turn)] : [], Build = GameUpdate.DayOf(GameBuild), Source = source, Bought = bought } : null;
    }
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(OwnLapDocument))]
internal sealed partial class TargetJson : JsonSerializerContext;
