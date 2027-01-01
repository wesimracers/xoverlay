using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>A side of the car, clockwise from its nose.</summary>
public enum CarSide : byte { Front, FrontRight, Right, RearRight, Rear, RearLeft, Left, FrontLeft }

public enum HitStrength : byte { None, Light, Hard }

/// <summary>What the game says about the body of the car. Unknown: it says nothing about it, as iRacing.</summary>
public enum BodyState : byte { Unknown, Sound, Damaged, Heavy }

/// <summary>
/// Where the player's car was hit. LMU and rFactor 2 say where the last thing has hit it, and which of eight places have got a dent, but not where those places are: a new dent belongs to the hit that came with
/// it. iRacing says only that the car has to be repaired. But the car feels every hit: whoever is hit at the nose is pushed back. So there the side is measured.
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
    /// <summary>Half of a car in metres: across and along.</summary>
    private const float HalfWide = 1, HalfLong = 2.3f;
    /// <summary>Seconds that a dent may come after its hit and before it.</summary>
    private const double After = 5, Before = 1;
    /// <summary>The side of every dent and of the part that has come off, -1 = nobody knows, and when they were first seen.</summary>
    private readonly sbyte[] _dentSides = new sbyte[Sides + 1];
    private readonly double[] _dentsAt = new double[Sides + 1];
    private bool _knowsDents;

    /// <summary>The strongest hit on this side since the car was sound.</summary>
    public HitStrength this[CarSide side] => _hits[(int)side];

    public bool WasHit => Array.Exists(_hits, static hit => hit != HitStrength.None);

    public BodyState Body => (Frame.Known & KnownFacts.BodyDamage) == 0 ? BodyState.Unknown
        : (Frame.Player.Trouble & (CarTrouble.HeavyBodyDamage | CarTrouble.PartLost)) != 0 ? BodyState.Heavy : (Frame.Player.Trouble & CarTrouble.BodyDamage) != 0 ? BodyState.Damaged : BodyState.Sound;

    // ---- a bent wheel ----

    /// <summary>
    /// Degrees of the steering wheel that he has to hold on a straight, more than before the car was hurt. In his race at Navarra on 1 January 2027 it was 3 after the first contact and 5.3 after the second one,
    /// and never more than 1.1 before.
    /// </summary>
    private const float Bends = 1.5f, BendsMuch = 4.5f;
    /// <summary>Seconds of straight driving: what the usual angle is taken from at least and at most, the same of the one after the hit, and how long the car may still swing after it.</summary>
    private const double UsualLeast = 10, UsualMost = 60, AfterLeast = 8, AfterMost = 15, Swings = 4;
    private double _usualFor, _nowFor, _hurtAt, _steeredAt;
    private float _usualAngle, _nowAngle;
    /// <summary>Where the last hit came from: 1 = right, -1 = left, 0 = nobody knows or from the front.</summary>
    private int _hitFrom;
    private HitStrength _bent;

    /// <summary>A front wheel does not point straight on any more. No game says it, but the driver has to hold against it.</summary>
    public bool IsBent => _bent != HitStrength.None;

    /// <summary>In the order left front, right front, left rear, right rear. It is the one at the side of the hit; without a side it can be either of the front ones.</summary>
    public HitStrength Bent(int wheel) => (wheel == 0 && _hitFrom <= 0) || (wheel == 1 && _hitFrom >= 0) ? _bent : HitStrength.None;

    private bool IsHurt => Body is BodyState.Damaged or BodyState.Heavy || Frame.Player.RepairNeeded || Frame.Player.OptionalRepairNeeded;

    private void FeelSteering(PlayerSample player)
    {
        var elapsed = Race.Now - _steeredAt;
        _steeredAt = Race.Now;
        if (!IsHurt) (_hurtAt, _nowFor, _nowAngle, _bent, _hitFrom) = (double.NaN, 0, 0, HitStrength.None, Race.Now - _hitAt > Swings ? 0 : _hitFrom);
        else if (double.IsNaN(_hurtAt)) _hurtAt = Race.Now;
        const float quick = 20, calm = 2, straight = 0.05f, slide = 25;
        var angle = float.RadiansToDegrees(player.Steering);
        if (!(elapsed is > 0 and < Longest) || !player.Driving || Frame.PlayerCar.OnPitRoad || !(player.Speed > quick && MathF.Abs(player.LatAccel) < calm && MathF.Abs(player.YawRate) < straight && MathF.Abs(angle) < slide)) return;
        if (!IsHurt)
        {
            _usualFor = Math.Min(UsualMost, _usualFor + elapsed);
            _usualAngle += (angle - _usualAngle) * (float)(elapsed / _usualFor);
            return;
        }
        if (Race.Now - Math.Max(_hurtAt, _hitAt) < Swings) return;
        _nowFor = Math.Min(AfterMost, _nowFor + elapsed);
        _nowAngle += (angle - _nowAngle) * (float)(elapsed / _nowFor);
        if (_nowFor < AfterLeast || _usualFor < UsualLeast) return;
        // It does not get better by itself: only a repair ends it.
        var off = MathF.Abs(_nowAngle - _usualAngle);
        _bent = (HitStrength)Math.Max((byte)_bent, (byte)(off > BendsMuch ? HitStrength.Hard : off > Bends ? HitStrength.Light : HitStrength.None));
    }

    public override void Reset()
    {
        (_usualFor, _nowFor, _hurtAt, _steeredAt, _usualAngle, _nowAngle, _hitFrom, _bent) = (0, 0, double.NaN, double.NaN, 0, 0, 0, HitStrength.None);
        Array.Clear(_hits);
        Array.Fill(_dentSides, (sbyte)-1);
        Array.Fill(_dentsAt, double.NaN);
        _knowsDents = false;
        (_seen, _hitAt, _fastRepairs, _isRepaired) = (double.NaN, double.NegativeInfinity, -1, false);
    }

    public override void Update()
    {
        if (Race.Me < 0) return;
        var player = Frame.Player;
        Repair(player);
        FeelSteering(player);
        if (Body == BodyState.Sound || player.Dents != 0)
        {
            TakeDents(player);
            (_along, _across, _seen) = (player.LongAccel, player.LatAccel, Race.Now);
            return;
        }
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

    /// <summary>What the game says about its eight places, and about parts that have come off.</summary>
    private void TakeDents(PlayerSample player)
    {
        Array.Clear(_hits);
        for (var i = 0; i <= Sides; i++)
        {
            var level = i < Sides ? (byte)((player.Dents >> (4 * i)) & 15) : (player.Trouble & CarTrouble.PartLost) != 0 ? (byte)2 : (byte)0;
            if (level == 0)
            {
                (_dentSides[i], _dentsAt[i]) = (-1, double.NaN);
                continue;
            }
            // One that was there before we came could be from any hit.
            if (double.IsNaN(_dentsAt[i])) _dentsAt[i] = _knowsDents ? Frame.SessionTime : double.NegativeInfinity;
            if (_dentSides[i] < 0 && _dentsAt[i] - player.ImpactAt is >= -Before and <= After)
            {
                _dentSides[i] = (sbyte)SideOf(player.ImpactRight / HalfWide, player.ImpactForward / HalfLong);
                _hitFrom = Math.Sign(player.ImpactRight);
            }
            if (_dentSides[i] is >= 0 and var side) _hits[side] = (HitStrength)Math.Max((byte)_hits[side], (byte)(level > 1 ? HitStrength.Hard : HitStrength.Light));
        }
        _knowsDents = true;
    }

    private static int SideOf(float right, float forward) => float.IsNaN(right + forward) ? -1 : ((int)MathF.Round(MathF.Atan2(right, forward) / MathF.Tau * Sides) + Sides) % Sides;

    /// <summary>The hit comes from where the car is pushed away from. Its strongest moment tells the side: afterwards the car swings back.</summary>
    private void Hit(float pushed, float aside, float force)
    {
        if (Race.Now - _hitAt > OneHit) (_hitAt, _peak) = (Race.Now, 0);
        else if (force <= _peak) return;
        // The same hit has been written down for another side at first.
        else _hits[_side] = _before;
        _peak = force;
        _side = SideOf(aside, -pushed);
        _hitFrom = (CarSide)_side is CarSide.Front or CarSide.Rear ? 0 : aside > 0 ? 1 : -1;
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
