using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What the driver has to do right now, from his pedals, his hands and the side force on the car.</summary>
internal sealed class TrackEffort
{
    /// <summary>Seconds a load stays after its reason has gone, and the time constant that smooths force and hands.</summary>
    private const double Hold = 0.3, Smooth = 0.1;
    /// <summary>Shares of the hardest side force of a normal lap: a bend, and a hard one.</summary>
    private const float Bend = 0.4f, HardBend = 0.6f;
    /// <summary>Steering wheel in radians per second: nine tenths of a lap are slower than this. And m/s below which a car stands or is pushed around.</summary>
    private const float HastyHands = 1.2f, Crawling = 5;
    /// <summary>m/s2, until the first corners have shown more. In a spin a car feels more than on any lap, so the largest value counts a little less.</summary>
    private const float UsualForce = 15, OfTheLargest = 0.85f;
    private readonly double[] _seenAt = new double[4];
    private float _force, _hands, _steering, _fullThrottle;
    private double _feltAt, _freeSince;

    public TrackZone Zone { get; private set; }
    public byte Load { get; private set; }
    /// <summary>NaN in a corner.</summary>
    public float SecondsSinceExit { get; private set; }
    /// <summary>The hardest side force of a normal lap, m/s2: 98 of 100 readings are below.</summary>
    public float HardestForce { get; set; }

    public void Reset()
    {
        Rest();
        (HardestForce, _force, _hands, _fullThrottle, _feltAt) = (UsualForce, 0, 0, 0.5f, 0);
    }

    /// <summary>Nobody drives.</summary>
    public void Rest()
    {
        (Zone, Load, SecondsSinceExit, _freeSince) = (TrackZone.Unknown, 0, float.NaN, double.NaN);
        Array.Fill(_seenAt, double.NegativeInfinity);
    }

    /// <summary>Some pedals never reach the end: what the driver himself calls full throttle counts.</summary>
    public float ThrottleOf(PlayerSample player) => player.Throttle / _fullThrottle;

    /// <param name="easy">The car rolls along: in the pit lane, behind the safety car, before the start. Then half throttle is no work.</param>
    public void Feel(PlayerSample player, double now, bool pits, bool easy, bool sliding)
    {
        if (player.Throttle > _fullThrottle) _fullThrottle = Math.Min(player.Throttle, 1);
        var passed = Math.Clamp(now - _feltAt, 0, 1);
        var fresh = (float)(1 - Math.Exp(-passed / Smooth));
        // The accelerometer would also feel the banking.
        var force = MathF.Abs(player.YawRate * player.Speed);
        if (!float.IsNaN(force)) _force += (force - _force) * fresh;
        var hands = MathF.Abs(player.Steering - _steering) / (float)passed;
        if (float.IsFinite(hands)) _hands += (hands - _hands) * fresh;
        (_feltAt, _steering) = (now, player.Steering);
        HardestForce = Math.Max(HardestForce, _force * OfTheLargest);

        // On the grid the driver may hold the brake for minutes, and has all the time in the world.
        var share = _force / HardestForce;
        var drives = player.Speed > Crawling;
        var braking = drives && player.Brake > TrackLap.BrakeOn;
        var lifting = drives && !easy && ThrottleOf(player) < TrackLap.FullThrottle;
        var level = braking || sliding || (_hands > HastyHands && share > HardBend) ? 3 : lifting || share > HardBend ? 2 : share > Bend ? 1 : 0;
        Load = 0;
        for (var load = 1; load < _seenAt.Length; load++)
        {
            if (level >= load) _seenAt[load] = now;
            if (now - _seenAt[load] < Hold) Load = (byte)load;
        }
        if (level >= TrackModel.BusyFrom) _freeSince = double.NaN;
        else if (double.IsNaN(_freeSince)) _freeSince = now;
        SecondsSinceExit = (float)(now - _freeSince);
        var drivesOut = player.LongAccel > 0.5f && player.Throttle > TrackLap.BrakeOn;
        var turns = share > Bend || (lifting && Zone != TrackZone.Straight);
        Zone = pits ? TrackZone.PitLane : braking ? TrackZone.Braking : !turns ? TrackZone.Straight : drivesOut ? TrackZone.Exit : TrackZone.Corner;
    }
}
