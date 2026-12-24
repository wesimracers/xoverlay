using System.Buffers.Binary;
using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;

namespace Wsr.Core.Race;

/// <summary>
/// The driver's own best lap on a track in a car, everything of it. Packed, because the knowledge of all cars and tracks stays in
/// memory: for every step seven bytes.
/// </summary>
/// <param name="Steps">Time to the next step in twentieths of a millisecond (two bytes), speed in cm/s (two), throttle, brake, gear.</param>
internal sealed record OwnLapDocument(float Length, byte[] Steps) : KnowledgeDocument
{
    private const int Bytes = 7;
    private const double Tick = 0.00005;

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
        return new OwnLapDocument(lap.Length, packed);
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
        return seconds[^1] > 5 ? new TargetLap(Length, seconds, throttle, brake, gear) { Speed = speed, Build = GameUpdate.DayOf(GameBuild), Source = source, Bought = bought } : null;
    }
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(OwnLapDocument))]
internal sealed partial class TargetJson : JsonSerializerContext;
