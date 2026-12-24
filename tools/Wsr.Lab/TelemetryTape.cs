using System.Buffers.Binary;
using System.Text;
using Wsr.Core.Model;

namespace Wsr.Lab;

/// <summary>
/// Plays a telemetry file that iRacing wrote (.ibt), row by row as frames: only what the track and the driving need, and only
/// the player's car, because the files hold no other. Before the first row the car stands for some seconds, as it does live.
/// </summary>
internal sealed class TelemetryTape
{
    private const int StandsFor = 600;
    private static readonly string[] Wheels = ["LF", "RF", "LR", "RR"];
    private readonly byte[] _file;
    private readonly Dictionary<string, (int Type, int At)> _channels = [];
    private readonly int _rowLength, _firstRow, _rows;
    private readonly string _text;

    public TelemetryTape(string path)
    {
        _file = File.ReadAllBytes(path);
        var (textLength, textAt, count, list) = (Int(16), Int(20), Int(24), Int(28));
        (_rowLength, _firstRow) = (Int(36), Int(52));
        _rows = (_file.Length - _firstRow) / _rowLength;
        for (var i = 0; i < count; i++)
        {
            var name = Encoding.ASCII.GetString(_file, list + (144 * i) + 16, 32);
            _channels[name[..name.IndexOf('\0')]] = (Int(list + (144 * i)), Int(list + (144 * i) + 4));
        }
        _text = Encoding.Latin1.GetString(_file, textAt, textLength);
    }

    /// <summary>Every file is a session of its own.</summary>
    public RaceInfo Info(long session)
    {
        _ = int.TryParse(Fact("TrackNumTurns"), out var turns);
        var metres = float.TryParse(Fact("TrackLength").Split(' ')[0], out var kilometres) ? kilometres * 1000 : float.NaN;
        var car = Fact("DriverCarIdx") is { Length: > 0 } me && _text.IndexOf($"- CarIdx: {me}", StringComparison.Ordinal) is > 0 and var at ? Fact("CarPath", at) : "unknown";
        return new RaceInfo
        {
            Sim = Sim.IRacing, Version = session, SessionId = session, GameBuild = Fact("BuildVersion"), Sessions = [new SessionItem(0, SessionKind.Practice, "Practice", double.NaN, -1)],
            Track = new TrackInfo { Key = $"iracing-{Fact("TrackID")}", Name = Fact("TrackName"), Layout = Fact("TrackConfigName"), LengthMetres = metres, TurnCount = turns },
            Drivers = [new DriverEntry { CarIndex = 0, EntryId = 1, ClassId = 1, CarPath = car }], PlayerCar = new PlayerCarInfo { Path = car },
        };
    }

    public IEnumerable<Frame> Read(long session, double clock)
    {
        var frame = new Frame();
        for (var number = 1 - StandsFor; number < _rows; number++)
        {
            var row = Math.Max(1, number);
            frame.Clear();
            var early = Math.Min(0, (number - 1) / 60.0);
            (frame.Sim, frame.SessionId, frame.SessionIndex, frame.Phase, frame.PlayerIndex, frame.CarCount) = (Sim.IRacing, session, 0, SessionPhase.Racing, 0, 1);
            (frame.SessionTime, frame.Clock) = (Value(row, "SessionTime") + early, clock + ((number + StandsFor) / 60.0));
            Fill(frame, row);
            yield return frame;
        }
    }

    private void Fill(Frame frame, int row)
    {
        ref var car = ref frame.Cars[0];
        car.SeenAt = frame.SessionTime;
        car.LapFraction = Math.Clamp(Number(row, "LapDistPct"), 0, 0.9999999f);
        car.OnPitRoad = Number(row, "OnPitRoad") > 0;
        car.Spot = _channels.ContainsKey("PlayerTrackSurface") ? (TrackSpot)(int)Number(row, "PlayerTrackSurface") : TrackSpot.OnTrack;
        car.LapsCompleted = (int)(_channels.ContainsKey("LapCompleted") ? Number(row, "LapCompleted") : Number(row, "Lap") - 1);
        car.Lap = car.LapsCompleted + 1;
        car.LastLap = Number(row, "LapLastLapTime") is > 0 and var last ? last : float.NaN;
        car.Tyre = 'D';
        car.Speed = Number(row, "Speed");
        var player = frame.Player;
        player.Driving = true;
        (player.Speed, player.ForwardSpeed, player.SideSpeed, player.YawRate) = (car.Speed, Number(row, "VelocityX"), Number(row, "VelocityY"), Number(row, "YawRate"));
        (player.Heading, player.Pitch, player.Steering) = (Number(row, "YawNorth"), Number(row, "Pitch"), Number(row, "SteeringWheelAngle"));
        (player.Throttle, player.Brake) = (Number(row, "Throttle"), Number(row, "Brake"));
        (player.LatAccel, player.LongAccel, player.VertAccel, player.Gear) = (Number(row, "LatAccel"), Number(row, "LongAccel"), Number(row, "VertAccel"), (sbyte)Number(row, "Gear"));
        player.AbsActive = Number(row, "BrakeABSactive") > 0;
        player.FuelLitres = Number(row, "FuelLevel");
        for (var wheel = 0; wheel < Wheels.Length; wheel++)
            player.Ground[wheel] = Number(row, $"Tire{Wheels[wheel]}_RumblePitch") switch { > 0 => GroundKind.Kerb, 0 => GroundKind.Road, _ => GroundKind.Unknown };
        var wetness = (byte)Math.Max(1, Number(row, "TrackWetness") is >= 0 and var wet ? wet : 1);
        frame.Weather = WeatherSample.Unknown with { Wetness = wetness, WindSpeed = Number(row, "WindVel"), WindFrom = Number(row, "WindDir") };
    }

    private float Number(int row, string channel) => (float)Value(row, channel);

    private double Value(int row, string channel)
    {
        if (!_channels.TryGetValue(channel, out var one)) return double.NaN;
        var value = _file.AsSpan(_firstRow + (row * _rowLength) + one.At);
        return one.Type switch
        {
            0 or 1 => value[0],
            2 or 3 => BinaryPrimitives.ReadInt32LittleEndian(value),
            4 => BinaryPrimitives.ReadSingleLittleEndian(value),
            _ => BinaryPrimitives.ReadDoubleLittleEndian(value),
        };
    }

    private int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(_file.AsSpan(at));

    /// <summary>The first line with this name in the text of the file.</summary>
    private string Fact(string name, int from = 0)
    {
        var at = _text.IndexOf($" {name}:", from, StringComparison.Ordinal);
        if (at < 0) return "";
        at = _text.IndexOf(':', at) + 1;
        return _text[at.._text.IndexOf('\n', at)].Trim();
    }
}
