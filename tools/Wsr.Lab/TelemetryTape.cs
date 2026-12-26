using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Setup;

namespace Wsr.Lab;

/// <summary>
/// Plays a telemetry file that iRacing wrote (.ibt), row by row as frames: only what the track and the driving need, and only
/// the player's car, because the files hold no other. Before the first row the car stands for some seconds, as it does live.
/// </summary>
internal static class TelemetryTape
{
    private const int StandsFor = 600;
    private static readonly string[] Rumble = ["TireLF_RumblePitch", "TireRF_RumblePitch", "TireLR_RumblePitch", "TireRR_RumblePitch"];
    private static readonly string[] Channels =
    [
        .. Rumble,
        "SessionTime", "LapDistPct", "OnPitRoad", "PlayerTrackSurface", "LapCompleted", "LapLastLapTime", "Speed", "VelocityX", "VelocityY", "YawRate", "YawNorth", "Pitch", "SteeringWheelAngle",
        "Throttle", "Brake", "LatAccel", "LongAccel", "VertAccel", "Gear", "BrakeABSactive", "FuelLevel",
        "TrackWetness", "WindVel", "WindDir", "Lap",
    ];

    /// <param name="session">Every file is a session of its own.</param>
    /// <param name="clock">When it begins on our own clock.</param>
    public static void Play(string path, long session, double clock, Action<Frame, RaceInfo> each)
    {
        using var file = IbtFile.Open(path, NoCars.Instance) ?? throw new InvalidDataException($"{path} is no telemetry file");
        // His car is the only one there is, whatever number it had among the others.
        var me = file.Info.Driver(file.Player);
        var info = file.Info with { SessionId = session, Version = session, Sessions = [new SessionItem(0, SessionKind.Practice, "Practice", double.NaN, -1)], Drivers = [me is null ? null : me with { CarIndex = 0 }] };
        var frame = new Frame();
        var step = 1.0 / file.RowsPerSecond;
        file.Read(Channels, (number, row) =>
        {
            for (var early = number == 1 ? StandsFor : 0; early >= 0; early--)
            {
                frame.Clear();
                (frame.Sim, frame.SessionId, frame.SessionIndex, frame.Phase, frame.PlayerIndex, frame.CarCount) = (Sim.IRacing, session, 0, SessionPhase.Racing, 0, 1);
                (frame.SessionTime, frame.Clock) = (row[Array.IndexOf(Channels, "SessionTime")] - (early * step), clock + ((StandsFor + number - early) * step));
                Fill(frame, row);
                each(frame, info);
            }
        });
    }

    private static void Fill(Frame frame, ReadOnlySpan<double> row)
    {
        ref var car = ref frame.Cars[0];
        var player = frame.Player;
        (car.SeenAt, car.LapFraction, car.OnPitRoad, car.Tyre) = (frame.SessionTime, Math.Clamp(Of(row, "LapDistPct"), 0, 0.9999999f), Of(row, "OnPitRoad") > 0, 'D');
        car.Spot = Of(row, "PlayerTrackSurface") is >= 0 and var spot ? (TrackSpot)(int)spot : TrackSpot.OnTrack;
        car.LapsCompleted = (int)(Of(row, "LapCompleted") is >= 0 and var done ? done : Of(row, "Lap") - 1);
        (car.Lap, car.LastLap) = (car.LapsCompleted + 1, Of(row, "LapLastLapTime") is > 0 and var last ? last : float.NaN);
        (player.Driving, car.Speed, player.Speed) = (true, Of(row, "Speed"), Of(row, "Speed"));
        (player.ForwardSpeed, player.SideSpeed, player.YawRate) = (Of(row, "VelocityX"), Of(row, "VelocityY"), Of(row, "YawRate"));
        (player.Heading, player.Pitch, player.Steering) = (Of(row, "YawNorth"), Of(row, "Pitch"), Of(row, "SteeringWheelAngle"));
        (player.Throttle, player.Brake, player.Gear, player.AbsActive) = (Of(row, "Throttle"), Of(row, "Brake"), (sbyte)Of(row, "Gear"), Of(row, "BrakeABSactive") > 0);
        (player.LatAccel, player.LongAccel, player.VertAccel, player.FuelLitres) = (Of(row, "LatAccel"), Of(row, "LongAccel"), Of(row, "VertAccel"), Of(row, "FuelLevel"));
        for (var wheel = 0; wheel < Rumble.Length; wheel++) player.Ground[wheel] = Of(row, Rumble[wheel]) switch { > 0 => GroundKind.Kerb, 0 => GroundKind.Road, _ => GroundKind.Unknown };
        frame.Weather = WeatherSample.Unknown with { Wetness = (byte)(Of(row, "TrackWetness") is >= 1 and var wet ? wet : 1), WindSpeed = Of(row, "WindVel"), WindFrom = Of(row, "WindDir") };
    }

    private static float Of(ReadOnlySpan<double> row, string channel) => (float)row[Array.IndexOf(Channels, channel)];
}
