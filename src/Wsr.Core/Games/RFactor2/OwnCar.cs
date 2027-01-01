using Wsr.Core.Model;

namespace Wsr.Core.Games.RFactor2;

/// <summary>The instruments of the player's car, and what has to be remembered to read them right.</summary>
internal sealed class OwnCar
{
    private const float Gravity = 9.81f;
    /// <summary>ABS and traction control flicker every 10 to 15 ms while they work: one lasts this long.</summary>
    private const double AidLasts = 0.05;
    private readonly float[] _radius = new float[PlayerSample.Wheels], _deflection = new float[PlayerSample.Wheels];
    private double _clock, _absUntil, _tractionUntil, _fuelAt;
    private float _fuel, _mostPressure;
    private bool _battery, _celsiusBrakes;

    public OwnCar() => Forget();

    /// <summary>Another session or car.</summary>
    public void Forget()
    {
        Array.Fill(_radius, float.NaN);
        Array.Fill(_deflection, float.NaN);
        _clock = _absUntil = _tractionUntil = _fuelAt = double.NegativeInfinity;
        _fuel = float.NaN;
        _mostPressure = 0.4f;
        _battery = _celsiusBrakes = false;
    }

    /// <param name="lmu">The fields that only LMU fills are there.</param>
    /// <param name="clock">Session time of this reading.</param>
    /// <param name="isHere">This PC drives the car. Of one that is driven elsewhere only pedals and motion are alive.</param>
    public void Read(ReadOnlySpan<byte> car, PlayerSample player, double clock, bool lmu, bool isHere)
    {
        ReadPedals(car, player);
        ReadMotion(car, player);
        if (!isHere) return;
        ReadEngine(car, player, clock);
        if (lmu) ReadLmu(car, player, clock);
        else if (Raw.Number(car, CarAt.RearBrakeShare) is > 0 and < 1 and var rear) player.Controls[(int)InCarControl.BrakeBias] = 100 * (1 - rear);
        ReadWheels(car, player, clock, lmu);
        _clock = clock;
    }

    private static void ReadPedals(ReadOnlySpan<byte> car, PlayerSample player)
    {
        player.Throttle = Raw.Number(car, CarAt.Throttle);
        player.Brake = Raw.Number(car, CarAt.Brake);
        player.ClutchPedal = Raw.Number(car, CarAt.Clutch);
        player.Rpm = Raw.Number(car, CarAt.Rpm);
        player.Gear = (sbyte)Math.Clamp(Raw.Int(car, CarAt.Gear), -1, 20);
        // Only the fraction is always there. Without the range of the real wheel it is that of the wheel seen in the cockpit.
        var range = Raw.Single(car, CarAt.WheelRange) is > 0 and var real ? real : Raw.Single(car, CarAt.SeenWheelRange);
        player.SteeringLock = range > 0 ? float.DegreesToRadians(range / 2) : float.NaN;
        player.Steering = ToTheLeft(car) * player.SteeringLock;
    }

    /// <summary>How far the wheel is turned: 1 = all the way to the left, -1 = to the right.</summary>
    public static float ToTheLeft(ReadOnlySpan<byte> car) => Math.Clamp(-Raw.Number(car, CarAt.Steering), -1, 1);

    /// <summary>The car's own axes point left, up and back.</summary>
    private static void ReadMotion(ReadOnlySpan<byte> car, PlayerSample player)
    {
        player.Speed = SpeedOf(car, CarAt.Speed);
        player.ForwardSpeed = -Raw.Number(car, CarAt.Speed + 16);
        player.SideSpeed = Raw.Number(car, CarAt.Speed);
        player.YawRate = -Raw.Number(car, CarAt.Turning + 8);
        player.Heading = HeadingOf(car);
        // The middle row says how much of each axis points up. The game leaves gravity out of the forces.
        var (left, up, back) = (Raw.Number(car, CarAt.Axes + 24), Raw.Number(car, CarAt.Axes + 32), Raw.Number(car, CarAt.Axes + 40));
        player.LatAccel = Raw.Number(car, CarAt.Push) + (Gravity * left);
        player.VertAccel = Raw.Number(car, CarAt.Push + 8) + (Gravity * up);
        player.LongAccel = -Raw.Number(car, CarAt.Push + 16) - (Gravity * back);
        player.Pitch = MathF.Asin(Math.Clamp(-back, -1, 1));
        player.Roll = MathF.Asin(Math.Clamp(left, -1, 1));
    }

    public static float SpeedOf(ReadOnlySpan<byte> table, int at)
    {
        var (x, y, z) = (Raw.Double(table, at), Raw.Double(table, at + 8), Raw.Double(table, at + 16));
        return (float)Math.Sqrt((x * x) + (y * y) + (z * z)) is var speed && float.IsFinite(speed) ? speed : float.NaN;
    }

    /// <summary>Clockwise from north: x points east and z north.</summary>
    public static float HeadingOf(ReadOnlySpan<byte> car)
    {
        var heading = MathF.Atan2(-Raw.Number(car, CarAt.Axes + 16), -Raw.Number(car, CarAt.Axes + 64));
        return heading < 0 ? heading + MathF.Tau : heading;
    }

    private void ReadEngine(ReadOnlySpan<byte> car, PlayerSample player, double clock)
    {
        player.SteeringTorque = Raw.Number(car, CarAt.SteeringTorque);
        player.PitLimiter = Raw.Flag(car, CarAt.PitLimiter);
        player.WaterTemp = Raw.Positive(car, CarAt.WaterTemp);
        player.OilTemp = Raw.Positive(car, CarAt.OilTemp);
        // The level drops to 0 for a single reading now and then. A tank that really runs dry comes down slowly.
        var fuel = Raw.Number(car, CarAt.Fuel);
        if (fuel > 0 || !(_fuel > 1) || clock - _fuelAt > 0.5) (_fuel, _fuelAt) = (fuel, clock);
        player.FuelLitres = _fuel;
        player.FuelFraction = Math.Min(_fuel / Raw.Positive(car, CarAt.Tank), 1);
        // A car without a hybrid reads 0 all the time, a hybrid only when it is empty.
        var battery = Raw.Number(car, CarAt.Battery);
        _battery |= battery > 0;
        if (_battery) player.BatteryFraction = Math.Clamp(battery, 0, 1);
        if (Raw.Flag(car, CarAt.Overheating)) player.Trouble |= CarTrouble.WaterHot;
        if (Raw.Flag(car, CarAt.PartLost)) player.Trouble |= CarTrouble.PartLost;
        player.Dents = 0;
        for (var i = 0; i < 8; i++) player.Dents |= Math.Min(car[CarAt.Dents + i], (byte)2) << (4 * i);
        if (Raw.Double(car, CarAt.ImpactClock) is > 0 and var impact) (player.ImpactAt, player.ImpactRight, player.ImpactForward) = ((float)impact, -Raw.Number(car, CarAt.ImpactPlace), -Raw.Number(car, CarAt.ImpactPlace + 16));
        foreach (var dent in car.Slice(CarAt.Dents, 8)) player.Trouble |= dent switch { 0 => 0, 1 => CarTrouble.BodyDamage, _ => CarTrouble.BodyDamage | CarTrouble.HeavyBodyDamage };
    }

    private void ReadLmu(ReadOnlySpan<byte> car, PlayerSample player, double clock)
    {
        player.LapInvalid = Raw.Flag(car, CarAt.LapInvalid);
        if (Raw.Flag(car, CarAt.Abs)) _absUntil = clock + AidLasts;
        if (Raw.Flag(car, CarAt.TractionControl)) _tractionUntil = clock + AidLasts;
        player.AbsActive = clock < _absUntil;
        player.TractionControlActive = clock < _tractionUntil;
        ReadOnlySpan<(InCarControl Control, int At)> dials =
        [
            (InCarControl.TractionControl, CarAt.Tc), (InCarControl.TractionControl2, CarAt.TcCut), (InCarControl.TractionControl3, CarAt.TcSlip), (InCarControl.Abs, CarAt.AbsMap),
            (InCarControl.EngineMap, CarAt.MotorMap), (InCarControl.BrakeBiasMigration, CarAt.Migration), (InCarControl.AntiRollFront, CarAt.FrontBar), (InCarControl.AntiRollRear, CarAt.RearBar),
        ];
        var awake = false;
        foreach (var (control, at) in dials)
        {
            // A highest position of 0 means that the car does not have it.
            if (car[at + 1] == 0) continue;
            player.Controls[(int)control] = car[at];
            player.ControlMax[(int)control] = car[at + 1];
            awake = true;
        }
        // Until the car has been driven every setting reads 0, only the brake bias shows a number that looks real and is not.
        if (awake && Raw.Number(car, CarAt.RearBrakeShare) is > 0 and < 1 and var rear) player.Controls[(int)InCarControl.BrakeBias] = 100 * (1 - rear);
    }

    private void ReadWheels(ReadOnlySpan<byte> car, PlayerSample player, double clock, bool lmu)
    {
        player.FrontHeaveDeflection = Raw.Number(car, CarAt.FrontThird);
        player.RearHeaveDeflection = Raw.Number(car, CarAt.RearThird);
        if (lmu) player.OptimalTyreTemp = Raw.Single(car, CarAt.Wheels + WheelAt.BestTemp) is > 0 and var best ? best : float.NaN;
        var rolling = player.ForwardSpeed > 20 && player.Brake < 0.01f && player.Throttle < 0.02f && MathF.Abs(player.Steering) < 0.1f;
        var elapsed = (float)(clock - _clock);
        var (tread, heights) = (0f, 0f);
        for (var i = 0; i < PlayerSample.Wheels; i++)
        {
            var wheel = car.Slice(CarAt.Wheels + (i * WheelAt.Bytes), WheelAt.Bytes);
            for (var zone = 0; zone < 3; zone++)
            {
                var at = (i * 3) + zone;
                player.SurfaceTemp[at] = Raw.Celsius(wheel, WheelAt.SurfaceTemp + (zone * 8));
                player.CarcassTemp[at] = Raw.Celsius(wheel, WheelAt.InnerTemp + (zone * 8)) is var inner && !float.IsNaN(inner) ? inner : Raw.Celsius(wheel, WheelAt.CarcassTemp);
                player.TyreWear[at] = Math.Clamp(Raw.Number(wheel, WheelAt.Tread), 0, 1);
            }
            tread += player.TyreWear[i * 3];
            player.TyrePressure[i] = Raw.Positive(wheel, WheelAt.Pressure);
            player.BrakeTemp[i] = Brake(wheel, lmu);
            var pressure = Raw.Number(wheel, WheelAt.BrakePressure);
            if (pressure > _mostPressure) _mostPressure = pressure;
            player.BrakePressure[i] = pressure / _mostPressure;
            player.SuspensionForce[i] = Raw.Number(wheel, WheelAt.Force);
            player.RideHeight[i] = Raw.Number(wheel, WheelAt.Height) is < 0.5f and var height ? height : float.NaN;
            heights += MathF.Abs(player.RideHeight[i]);
            var deflection = Raw.Number(wheel, WheelAt.Deflection);
            player.ShockDeflection[i] = deflection;
            if (elapsed is > 0.001f and < 0.1f) player.ShockVelocity[i] = (deflection - _deflection[i]) / elapsed;
            _deflection[i] = deflection;
            player.WheelSpeed[i] = -Raw.Number(wheel, WheelAt.Rotation) * Radius(i, wheel, rolling ? player.ForwardSpeed : float.NaN);
            player.Ground[i] = GroundUnder(wheel);
            if (Raw.Flag(wheel, WheelAt.Flat)) player.Trouble |= (CarTrouble)((int)CarTrouble.FlatLeftFront << i);
            // if (Raw.Flag(wheel, WheelAt.Gone)) player.Trouble |= CarTrouble.PartLost;  // 270101-192315 CLA
            if (Raw.Flag(wheel, WheelAt.Gone)) player.Trouble |= CarTrouble.PartLost | (CarTrouble)((int)CarTrouble.GoneLeftFront << i);  // 270101-192315 CLA
        }
        // All four at nothing: not worn out, but not measured.
        if (tread == 0) Array.Fill(player.TyreWear, float.NaN);
        if (heights == 0) Array.Fill(player.RideHeight, float.NaN);
    }

    /// <summary>Kelvin, against LMU's own description. rFactor 2's cars differ: a reading below 250 can only be Celsius.</summary>
    private float Brake(ReadOnlySpan<byte> wheel, bool lmu)
    {
        var value = Raw.Positive(wheel, WheelAt.BrakeTemp);
        _celsiusBrakes |= !lmu && value < 250;
        return _celsiusBrakes ? value : Raw.Celsius(wheel, WheelAt.BrakeTemp);
    }

    /// <summary>The game gives the radius in whole centimetres, too coarse for slip: measured while the car rolls straight on.</summary>
    private float Radius(int i, ReadOnlySpan<byte> wheel, float speed)
    {
        var rough = wheel[WheelAt.Radius] / 100f;
        if (float.IsNaN(_radius[i]) && rough > 0) _radius[i] = rough;
        var measured = speed / -Raw.Number(wheel, WheelAt.Rotation);
        if (measured > rough * 0.9f && measured < rough * 1.1f) _radius[i] += (measured - _radius[i]) * 0.05f;
        return _radius[i];
    }

    private static GroundKind GroundUnder(ReadOnlySpan<byte> wheel)
    {
        var name = Raw.Text(wheel, WheelAt.Terrain, 16);
        if (name.StartsWith("RMBL"u8)) return GroundKind.Kerb;
        if (name.StartsWith("RDPAINT"u8)) return GroundKind.Paint;
        return wheel[WheelAt.Surface] switch { 0 or 1 => GroundKind.Road, 2 => GroundKind.Grass, 4 => GroundKind.Gravel, 5 => GroundKind.Kerb, _ => GroundKind.Other };
    }

    /// <summary>At least three wheels on grass, dirt or gravel.</summary>
    public static bool IsOffTrack(ReadOnlySpan<byte> car)
    {
        var off = 0;
        for (var i = 0; i < PlayerSample.Wheels; i++)
            if (car[CarAt.Wheels + (i * WheelAt.Bytes) + WheelAt.Surface] is >= 2 and <= 4) off++;
        return off >= 3;
    }
}
