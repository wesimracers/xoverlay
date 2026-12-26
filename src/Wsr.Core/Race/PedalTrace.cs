using Wsr.Core.Util;

namespace Wsr.Core.Race;

/// <summary>What hands and feet did at one moment.</summary>
/// <param name="Throttle">0 to 1, as is the brake.</param>
/// <param name="Wheel">Degrees of the steering wheel, positive to the left. NaN when the game does not say.</param>
/// <param name="Abs">It works at this moment.</param>
public readonly record struct PedalSample(float Throttle, float Brake, float Wheel, bool Abs);

/// <summary>
/// The pedals and the steering wheel of a little more than the last minute, sixty samples per second by our own clock, so a trace never stretches or shrinks. What the game has said comes at uneven moments: a sample is what
/// was true exactly then, worked out from the picture before and the one after it.
/// </summary>
public sealed class PedalTrace(RaceState race) : RaceModule(race)
{
    /// <summary>A power of two: a curve asks for thousands of samples in every picture, and dividing is slow.</summary>
    // public const int PerSecond = 30, Length = 60 * PerSecond;  // 261226-134130 CLA
    public const int PerSecond = 60, Length = 1 << 12;  // 261226-134130 CLA
    // private readonly (byte Throttle, byte Brake, bool Abs, sbyte Turn)[] _ring = new (byte, byte, bool, sbyte)[Length];  // 261226-134130 CLA
    // removed  261226-134130 CLA
    private readonly PedalSample[] _ring = new PedalSample[Length];
    private PedalSample _before, _rests;
    private int _gear;
    // private double _next;  // 261226-134130 CLA
    private double _beforeAt;  // 261226-134130 CLA

    /// <summary>Counts every sample ever taken, so an overlay knows how far to scroll.</summary>
    public long Taken { get; private set; }

    // public (byte Throttle, byte Brake, bool Abs, sbyte Turn) At(int back) => back >= 0 && back < Math.Min(Taken, Length) ? _ring[(int)((Taken - 1 - back) % Length)] : default;  // 261226-134130 CLA
    // removed  261226-134130 CLA
    /// <summary>When the next sample is due, see <see cref="RaceState.Now"/>. The newest one is a step older.</summary>
    public double NextAt { get; private set; }

    /// <summary>When a foot, the wheel or the gear has last moved, by more than a hand trembles that rests on it. See <see cref="RaceState.Now"/>.</summary>
    public double MovedAt { get; private set; }

    /// <summary>How his wheel belongs to the way in which the car turns.</summary>
    public WheelRuler Ruler { get; } = new();

    /// <param name="back">0 = the newest sample. Older than known gives a foot beside the pedals.</param>
    public PedalSample At(long back) => back >= 0 && back < Math.Min(Taken, Length) ? _ring[(Taken - 1 - back) & (Length - 1)] : new PedalSample(0, 0, float.NaN, false);

    // public override void Reset() => (Taken, _next) = (0, 0);  // 261226-134130 CLA
    public override void Reset()  // 261226-134130 CLA
    {
        (Taken, NextAt, MovedAt) = (0, 0, 0);
        Ruler.Reset();
    }

    public override void Update()
    {
        var player = Frame.Player;
        var now = new PedalSample(Share(player.Throttle), Share(player.Brake), float.RadiansToDegrees(player.Steering), player.AbsActive);
        // The game stood still, or begins: nothing is known about the time between.
        // if (Race.Now - _next > 1) _next = Race.Now;  // 261226-134130 CLA
        if (Race.Now - NextAt > 1) (NextAt, _before, _beforeAt) = (Race.Now, now, Race.Now);  // 261226-134130 CLA
        // for (var player = Frame.Player; _next <= Race.Now; _next += 1.0 / PerSecond) _ring[(int)(Taken++ % Length)] = (Share(player.Throttle), Share(player.Brake), player.AbsActive, TargetLap.TurnOf(player.YawRate));  // 261226-134130 CLA
        // removed  261226-134130 CLA
        for (; NextAt <= Race.Now; NextAt += 1.0 / PerSecond)
        {
            var share = Race.Now > _beforeAt ? (float)Math.Clamp((NextAt - _beforeAt) / (Race.Now - _beforeAt), 0, 1) : 1;
            _ring[Taken++ & (Length - 1)] = new PedalSample(Mix(_before.Throttle, now.Throttle), Mix(_before.Brake, now.Brake), float.IsNaN(_before.Wheel) ? now.Wheel : Mix(_before.Wheel, now.Wheel), now.Abs);

            float Mix(float older, float newer) => older + ((newer - older) * share);
        }
        if (MathF.Abs(now.Throttle - _rests.Throttle) + MathF.Abs(now.Brake - _rests.Brake) > 0.01f || MathF.Abs(now.Wheel - _rests.Wheel) > 0.5f || now.Abs != _rests.Abs || float.IsNaN(now.Wheel) != float.IsNaN(_rests.Wheel) || player.Gear != _gear)
            (_rests, _gear, MovedAt) = (now, player.Gear, Race.Now);
        (_before, _beforeAt) = (now, Race.Now);
        Ruler.Take(player.ForwardSpeed, player.YawRate, player.Steering);
    }

    // internal static byte Share(float value) => float.IsNaN(value) ? (byte)0 : (byte)(Math.Clamp(value, 0, 1) * 255);  // 261226-134130 CLA
    private static float Share(float value) => float.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);  // 261226-134130 CLA
}
