namespace Wsr.Core.Race;

/// <summary>The pedals of the last minute and how quickly the car turned, thirty samples per second by our own clock, so a trace never stretches or shrinks.</summary>
public sealed class PedalTrace(RaceState race) : RaceModule(race)
{
    public const int PerSecond = 30, Length = 60 * PerSecond;
    private readonly (byte Throttle, byte Brake, bool Abs, sbyte Turn)[] _ring = new (byte, byte, bool, sbyte)[Length];
    private double _next;

    /// <summary>Counts every sample ever taken, so an overlay knows how far to scroll.</summary>
    public long Taken { get; private set; }

    /// <summary>Throttle and brake as 0 to 255, the turn as in <see cref="TargetLap.TurnOf"/>.</summary>
    /// <param name="back">0 = the newest sample. Older than known gives zeros.</param>
    public (byte Throttle, byte Brake, bool Abs, sbyte Turn) At(int back) => back >= 0 && back < Math.Min(Taken, Length) ? _ring[(int)((Taken - 1 - back) % Length)] : default;

    public override void Reset() => (Taken, _next) = (0, 0);

    public override void Update()
    {
        // Pictures of the game that come slower than thirty per second count for more than one sample.
        if (Race.Now - _next > 1) _next = Race.Now;
        for (var player = Frame.Player; _next <= Race.Now; _next += 1.0 / PerSecond) _ring[(int)(Taken++ % Length)] = (Share(player.Throttle), Share(player.Brake), player.AbsActive, TargetLap.TurnOf(player.YawRate));
    }

    internal static byte Share(float value) => float.IsNaN(value) ? (byte)0 : (byte)(Math.Clamp(value, 0, 1) * 255);
}
