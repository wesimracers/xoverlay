using Wsr.Core.Model;

namespace Wsr.Core.Recording;

/// <summary>What happens with a field of a frame: it is written into a block or read back from it.</summary>
internal interface IFieldVisitor
{
    /// <summary>Changes now and then. Kept bit by bit, stored only when it changes.</summary>
    void Rare<T>(ref T value) where T : unmanaged;

    /// <summary>Changes all the time. Rounded to steps of 1 / 2^bits and stored with every reading.</summary>
    void Often(ref float value, int bits);

    /// <summary>Six readings of one sensor within one frame. They follow each other in time, so they are packed as one long row.</summary>
    void Slices(Span<float> values, int bits);
}

/// <summary>
/// The one list of everything in a <see cref="Frame"/>, for writing and for reading. New fields go to the END of
/// <see cref="Own"/>, <see cref="Car"/> or <see cref="Report"/>, wherever they stand in the frame: then older recordings stay
/// readable. A test fails when a field of the frame is missing here.
/// The steps are finer than anything the app calculates or shows: 5 mm on a lap of 5 km, 1 rpm, 1 ml of fuel, 0.02 degrees.
/// Times are not in the list: <see cref="FrameBlock"/> stores them against each other.
/// </summary>
internal static class FrameFields
{
    public static void Own<T>(Frame frame, ref T visit) where T : struct, IFieldVisitor, allows ref struct
    {
        visit.Rare(ref frame.Sim);
        visit.Rare(ref frame.Known);
        visit.Rare(ref frame.SessionIndex);
        visit.Rare(ref frame.Phase);
        visit.Rare(ref frame.LapLimit);
        frame.TimeOfDay = MathF.Round(frame.TimeOfDay);
        visit.Rare(ref frame.TimeOfDay);
        visit.Rare(ref frame.Flags);
        visit.Rare(ref frame.PitsOpen);
        visit.Rare(ref frame.ReplaySession);
        visit.Rare(ref frame.WatchedCar);
        visit.Rare(ref frame.PlayerIndex);
        visit.Rare(ref frame.CarCount);
        visit.Rare(ref frame.ReportCount);
        Player(frame.Player, ref visit);
        ref var weather = ref frame.Weather;
        visit.Often(ref weather.AirTemp, 6);
        visit.Often(ref weather.TrackTemp, 6);
        visit.Rare(ref weather.Wetness);
        visit.Rare(ref weather.DeclaredWet);
        visit.Often(ref weather.Rain, 12);
        visit.Often(ref weather.WindSpeed, 5);
        visit.Often(ref weather.WindFrom, 9);
        visit.Often(ref weather.Humidity, 9);
        visit.Often(ref weather.AirDensity, 10);
        visit.Often(ref weather.Fog, 9);
        visit.Often(ref weather.Rubber, 12);
        visit.Often(ref weather.SunHeight, 8);
        visit.Often(ref weather.SunFrom, 8);
        ref var machine = ref frame.Machine;
        visit.Often(ref machine.FrameRate, 0);
        visit.Often(ref machine.CpuMain, 6);
        visit.Often(ref machine.CpuPhysics, 6);
        visit.Often(ref machine.Gpu, 6);
        visit.Often(ref machine.PageFaults, 0);
        visit.Often(ref machine.ClockSkew, 8);
        visit.Rare(ref frame.Player.ImpactAt);
        visit.Rare(ref frame.Player.ImpactRight);
        visit.Rare(ref frame.Player.ImpactForward);
        visit.Rare(ref frame.Player.Dents);
    }

    private static void Player<T>(PlayerSample player, ref T visit) where T : struct, IFieldVisitor, allows ref struct
    {
        visit.Rare(ref player.Driving);
        visit.Rare(ref player.InGarage);
        visit.Rare(ref player.GarageScreenVisible);
        visit.Rare(ref player.InReplay);
        visit.Rare(ref player.DriverMark);
        visit.Often(ref player.Throttle, 10);
        visit.Often(ref player.Brake, 10);
        visit.Often(ref player.ClutchPedal, 10);
        visit.Often(ref player.Handbrake, 10);
        visit.Often(ref player.Steering, 12);
        visit.Rare(ref player.SteeringLock);
        visit.Rare(ref player.Gear);
        visit.Often(ref player.Rpm, 0);
        visit.Rare(ref player.ShiftRpm);
        visit.Often(ref player.Speed, 8);
        visit.Often(ref player.ForwardSpeed, 9);
        visit.Often(ref player.SideSpeed, 10);
        visit.Often(ref player.SteeringTorque, 5);
        visit.Often(ref player.YawRate, 12);
        visit.Often(ref player.Pitch, 12);
        visit.Often(ref player.Roll, 12);
        visit.Often(ref player.LatAccel, 6);
        visit.Often(ref player.LongAccel, 6);
        visit.Often(ref player.VertAccel, 5);
        visit.Often(ref player.Heading, 12);
        visit.Rare(ref player.AbsActive);
        visit.Rare(ref player.TractionControlActive);
        visit.Rare(ref player.PitLimiter);
        visit.Often(ref player.DeltaToBest, 10);
        visit.Often(ref player.FuelLitres, 10);
        visit.Often(ref player.FuelFraction, 15);
        visit.Often(ref player.FuelUseKgPerHour, 3);
        visit.Often(ref player.EnergyFraction, 15);
        visit.Often(ref player.BatteryFraction, 12);
        Rare(player.Controls, ref visit);
        Rare(player.ControlMax, ref visit);
        Often(player.CarcassTemp, 4, ref visit);
        Often(player.SurfaceTemp, 4, ref visit);
        Often(player.TyreWear, 14, ref visit);
        Often(player.TyrePressure, 4, ref visit);
        Often(player.TyreDistance, 0, ref visit);
        Rare(player.Ground, ref visit);
        Often(player.SuspensionForce, -2, ref visit);
        visit.Rare(ref player.OptimalTyreTemp);
        Often(player.BrakeTemp, 1, ref visit);
        Often(player.BrakePressure, 10, ref visit);
        Often(player.RideHeight, 14, ref visit);
        Often(player.ShockDeflection, 14, ref visit);
        Often(player.ShockVelocity, 9, ref visit);
        visit.Often(ref player.FrontHeaveDeflection, 14);
        visit.Often(ref player.RearHeaveDeflection, 14);
        visit.Often(ref player.SplitterHeight, 14);
        Often(player.WheelSpeed, 7, ref visit);
        visit.Rare(ref player.HasFastData);
        visit.Slices(player.FastVertAccel, 3);
        for (var wheel = 0; wheel < PlayerSample.Wheels; wheel++) visit.Slices(player.FastShockVelocity.AsSpan(wheel * PlayerSample.FastSlices, PlayerSample.FastSlices), 7);
        visit.Rare(ref player.Incidents);
        visit.Rare(ref player.TeamIncidents);
        visit.Rare(ref player.Beside);
        visit.Rare(ref player.InPitStall);
        visit.Rare(ref player.PitServiceActive);
        visit.Rare(ref player.StallStatus);
        visit.Rare(ref player.PitRequest);
        visit.Rare(ref player.PitFuelRequest);
        visit.Rare(ref player.PitTyreRequest);
        visit.Often(ref player.RepairSeconds, 7);
        visit.Often(ref player.OptionalRepairSeconds, 7);
        visit.Often(ref player.TowSeconds, 7);
        visit.Rare(ref player.LapInvalid);
        visit.Rare(ref player.RepairNeeded);
        visit.Rare(ref player.OptionalRepairNeeded);
        visit.Rare(ref player.Trouble);
        visit.Often(ref player.WaterTemp, 4);
        visit.Often(ref player.OilTemp, 4);
        visit.Rare(ref player.TyreSetsLeft);
        visit.Rare(ref player.FastRepairsLeft);
    }

    public static void Car<T>(ref CarSample car, ref T visit) where T : struct, IFieldVisitor, allows ref struct
    {
        visit.Rare(ref car.Spot);
        visit.Rare(ref car.OnPitRoad);
        visit.Rare(ref car.Lap);
        visit.Rare(ref car.LapsCompleted);
        // Just before the line must not become the line.
        car.LapFraction = MathF.Min(car.LapFraction, 1 - (1f / (1 << 20)));
        visit.Often(ref car.LapFraction, 20);
        visit.Often(ref car.SimTimeAtPosition, 10);
        visit.Often(ref car.TimeBehindLeader, 10);
        visit.Rare(ref car.LastLap);
        visit.Rare(ref car.BestLap);
        visit.Rare(ref car.Position);
        visit.Rare(ref car.ClassPosition);
        visit.Rare(ref car.Tyre);
        visit.Rare(ref car.Outcome);
        visit.Rare(ref car.PitStops);
        visit.Rare(ref car.Sector);
        Sectors(ref car.RunningSectors, ref visit);
        Sectors(ref car.LastSectors, ref visit);
        Sectors(ref car.BestLapSectors, ref visit);
        visit.Rare(ref car.TyreIndex);
        visit.Rare(ref car.Flags);
        visit.Rare(ref car.Incidents);
        visit.Rare(ref car.FastRepairsUsed);
        visit.Rare(ref car.TrackLimitPoints);
        visit.Rare(ref car.PenaltyCount);
        visit.Often(ref car.FuelFraction, 15);
        visit.Often(ref car.EnergyFraction, 15);
        visit.Often(ref car.Speed, 4);
        visit.Often(ref car.Rpm, -6);
        visit.Rare(ref car.Gear);
        visit.Often(ref car.Steering, 4);
        visit.Often(ref car.X, 4);
        visit.Often(ref car.Z, 4);
    }

    public static void Report<T>(ref GameReport report, ref T visit) where T : struct, IFieldVisitor, allows ref struct
    {
        var (kind, car, other, value, cause, penalty, reason) = report;
        visit.Rare(ref kind);
        visit.Rare(ref car);
        visit.Rare(ref other);
        visit.Rare(ref value);
        visit.Rare(ref cause);
        visit.Rare(ref penalty);
        visit.Rare(ref reason);
        report = new GameReport(kind, car, other, value, cause, penalty, reason);
    }

    private static void Sectors<T>(ref Splits splits, ref T visit) where T : struct, IFieldVisitor, allows ref struct
    {
        var (one, two) = splits;
        visit.Rare(ref one);
        visit.Rare(ref two);
        splits = new Splits(one, two);
    }

    private static void Rare<T, TValue>(TValue[] values, ref T visit) where T : struct, IFieldVisitor, allows ref struct where TValue : unmanaged
    {
        foreach (ref var value in values.AsSpan()) visit.Rare(ref value);
    }

    private static void Often<T>(float[] values, int bits, ref T visit) where T : struct, IFieldVisitor, allows ref struct
    {
        foreach (ref var value in values.AsSpan()) visit.Often(ref value, bits);
    }
}
