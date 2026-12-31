using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>A side of the car, clockwise from its nose.</summary>
public enum CarSide : byte { Front, FrontRight, Right, RearRight, Rear, RearLeft, Left, FrontLeft }

public enum HitStrength : byte { None, Light, Hard }

/// <summary>What the game says about the body of the car. Unknown: it says nothing about it, as iRacing.</summary>
public enum BodyState : byte { Unknown, Sound, Damaged, Heavy }

/// <summary>
/// Where the player's car was hit. No game says which side is broken in a way that can be read safely: LMU and rFactor 2 say only how bad it is, iRacing only that it has to be repaired.
/// But the car feels every hit: whoever is hit at the nose is pushed back. So the side is measured, and what the game knows about the damage stands beside it.
/// </summary>
public sealed class DamageBook(RaceState race) : RaceModule(race)
{
    public const int Sides = 8;
    /// <summary>
    /// m/s², and as much more than a moment before. The quickest cars brake with sixty, and a kerb pushes sideways with twenty; a wall or another car pushes with hundreds. While he brakes hard only what is
    /// beyond any brake counts.
    /// </summary>
    private const float Felt = 50, FeltInBraking = 80, Strong = 130;
    /// <summary>Seconds: over which a normal force is averaged, and in which everything belongs to one hit. The first look after a jump of the clock says nothing.</summary>
    private const double Usual = 0.25, OneHit = 0.7, Longest = 0.5;
    private readonly HitStrength[] _hits = new HitStrength[Sides];
    private float _along, _across, _peak;
    private double _seen, _hitAt;
    private int _side, _fastRepairs;
    private HitStrength _before;
    private bool _isRepaired;

    /// <summary>The strongest hit on this side since the car was sound.</summary>
    public HitStrength this[CarSide side] => _hits[(int)side];

    public bool WasHit => Array.Exists(_hits, static hit => hit != HitStrength.None);

    public BodyState Body => (Frame.Known & KnownFacts.BodyDamage) == 0 ? BodyState.Unknown
        : (Frame.Player.Trouble & (CarTrouble.HeavyBodyDamage | CarTrouble.PartLost)) != 0 ? BodyState.Heavy : (Frame.Player.Trouble & CarTrouble.BodyDamage) != 0 ? BodyState.Damaged : BodyState.Sound;

    public override void Reset()
    {
        Array.Clear(_hits);
        (_seen, _hitAt, _fastRepairs, _isRepaired) = (double.NaN, double.NegativeInfinity, -1, false);
    }

    public override void Update()
    {
        if (Race.Me < 0) return;
        var player = Frame.Player;
        Repair(player);
        var elapsed = Race.Now - _seen;
        var (along, across) = (player.LongAccel, player.LatAccel);
        // Being set down in the garage or towed is no hit.
        if (!player.Driving || player.InGarage || player.InPitStall || float.IsNaN(along) || float.IsNaN(across))
        {
            _seen = double.NaN;
            return;
        }
        _seen = Race.Now;
        if (!(elapsed is >= 0 and < Longest))
        {
            (_along, _across) = (along, across);
            return;
        }
        var (pushed, aside) = (along - _along, across - _across);
        // Letting go of the brake is a jump too, but no force: only what tyres can not do, and what comes at once, is a hit.
        var jump = MathF.Sqrt((pushed * pushed) + (aside * aside));
        var force = jump > 0 ? Math.Min(jump, ((along * pushed) + (across * aside)) / jump) : 0;
        if (force > (player.Brake > 0.3f && pushed < 0 && MathF.Abs(aside) < Felt ? FeltInBraking : Felt)) Hit(pushed, aside, force);
        // A hit does not become the usual force.
        else if (elapsed > 0 && Race.Now - _hitAt > OneHit)
        {
            var share = (float)Math.Min(1, elapsed / Usual);
            (_along, _across) = (_along + (pushed * share), _across + (aside * share));
        }
    }

    /// <summary>The hit comes from where the car is pushed away from. Its strongest moment tells the side: afterwards the car swings back.</summary>
    private void Hit(float pushed, float aside, float force)
    {
        if (Race.Now - _hitAt > OneHit) (_hitAt, _peak) = (Race.Now, 0);
        else if (force <= _peak) return;
        // The same hit has been written down for another side at first.
        else _hits[_side] = _before;
        _peak = force;
        _side = ((int)MathF.Round(MathF.Atan2(aside, -pushed) / MathF.Tau * Sides) + Sides) % Sides;
        _before = _hits[_side];
        _hits[_side] = (HitStrength)Math.Max((byte)_before, (byte)(force > Strong ? HitStrength.Hard : HitStrength.Light));
    }

    /// <summary>All of it is gone after a repair in the pits, with a fast repair, and in the garage outside of a race.</summary>
    private void Repair(PlayerSample player)
    {
        var used = Frame.PlayerCar.FastRepairsUsed;
        var isNew = _fastRepairs >= 0 && used > _fastRepairs;
        _fastRepairs = used;
        var isWork = player.InPitStall && (player.RepairSeconds > 0 || player.OptionalRepairSeconds > 0);
        // iRacing counts both down to nothing. Whoever leaves before that keeps what is left.
        if (isWork) _isRepaired = true;
        else if (_isRepaired && player.InPitStall) isNew = true;
        if (!player.InPitStall || isNew) _isRepaired = false;
        if (isNew || (player.InGarage && !Race.Session.IsRace) || Body == BodyState.Sound) Array.Clear(_hits);
    }
}
