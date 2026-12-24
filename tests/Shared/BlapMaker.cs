using System.Buffers.Binary;
using System.Text;
using Wsr.Core.Race;

namespace Wsr.Tests;

/// <summary>Writes invented laps in the form of iRacing's best-lap files. The real ones belong to those who drove them.</summary>
internal static class BlapMaker
{
    /// <param name="driverId">Of whoever drove it.</param>
    /// <param name="bend">How the road turns, 1 / metres by metres from the line, positive to the left. Null = straight on.</param>
    /// <param name="borders">Where the sectors begin, as lap fractions; the first is 0.</param>
    public static byte[] Write(TargetLap lap, string car = "testcar", string track = @"invented\gp", string driver = "Test Driver", string build = "2026.12.08.01", int driverId = 100001, Func<float, float>? bend = null, params float[] borders)
    {
        if (borders.Length == 0) borders = [0, 0.3f, 0.7f];
        var file = new MemoryStream();
        var head = new byte[1472];
        "BLAP"u8.CopyTo(head);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(4), 3);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(12), driverId);
        Encoding.Latin1.GetBytes(driver).CopyTo(head, 16);
        Encoding.Latin1.GetBytes(car).CopyTo(head, 144);
        Encoding.Latin1.GetBytes(track).CopyTo(head, 1342);
        Encoding.Latin1.GetBytes(build).CopyTo(head, 1406);
        BinaryPrimitives.WriteSingleLittleEndian(head.AsSpan(1460), lap.Time);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(1464), 3);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(1468), borders.Length);
        file.Write(head);
        var rows = new MemoryStream();
        var number = new byte[4];
        for (var sector = 0; sector < borders.Length; sector++)
        {
            var (from, until) = (borders[sector], sector + 1 < borders.Length ? borders[sector + 1] : 1);
            var (began, metres) = (lap.SecondsAt(from), (until - from) * lap.Length);
            var count = (int)(metres / 2) + 1;
            Float(file, from * lap.Length);
            Float(file, until * lap.Length);
            Int(file, count);
            Float(file, metres / (count - 1));
            Float(file, 0);
            Float(file, 0);
            Float(file, lap.SecondsAt(until) - began);
            Int(file, 3);
            for (var row = 0; row < count; row++)
            {
                var place = from + ((until - from) * row / (count - 1));
                var (throttle, brake, gear) = lap.PedalsAt(place);
                Float(rows, lap.SecondsAt(place) - began);
                Float(rows, SideAt(place * lap.Steps));
                Float(rows, HeadingAt(place * lap.Steps));
                for (var i = 0; i < 3; i++) Int(rows, 0);
                rows.Write([throttle, brake, 255, (byte)(gear + 1)]);
            }
        }
        rows.WriteTo(file);
        return file.ToArray();

        float SideAt(float step)
        {
            if (lap.Side.Length == 0) return 0;
            var before = Math.Clamp((int)step, 0, lap.Steps - 1);
            return lap.Side[before] + ((step - before) * (lap.Side[before + 1] - lap.Side[before]));
        }

        // The way the road goes, and how the car moves across it. Within half a turn, as the game writes it.
        float HeadingAt(float step)
        {
            var metres = lap.Length / lap.Steps;
            double road = 0;
            for (var i = 0f; bend is not null && i < step; i++) road += bend((i + 0.5f) * metres) * metres;
            return (float)Math.IEEERemainder(road + Math.Atan((SideAt(step + 1) - SideAt(step - 1)) / (2 * metres)), Math.Tau);
        }

        void Float(Stream to, float value)
        {
            BinaryPrimitives.WriteSingleLittleEndian(number, value);
            to.Write(number);
        }

        void Int(Stream to, int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(number, value);
            to.Write(number);
        }
    }

    /// <summary>A lap of 3 km with three corners. For each corner: where he brakes, where he is slowest and how slow (m/s), where the foot goes down again. Metres.</summary>
    public static TargetLap Lap(params (float Brakes, float Apex, float Slowest, float Throttle)[] corners)
    {
        const float length = 3000, top = 70, braking = 14, pulling = 6;
        if (corners.Length == 0) corners = [(500, 620, 25, 640), (1300, 1400, 35, 1410), (2300, 2450, 20, 2475)];
        var steps = (int)(length / TargetLap.Step);
        var speed = new float[steps + 1];
        var (throttle, brake, gear) = (new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1]);
        Array.Fill(speed, top);
        Array.Fill(throttle, (byte)255);
        foreach (var corner in corners)
            for (var i = 0; i <= steps; i++)
            {
                var at = i * length / steps;
                var way = at < corner.Apex ? corner.Apex - at : at - corner.Apex;
                speed[i] = Math.Min(speed[i], MathF.Sqrt((corner.Slowest * corner.Slowest) + (2 * (at < corner.Apex ? braking : pulling) * way)));
                if (at >= corner.Brakes && at < corner.Throttle) (throttle[i], brake[i]) = (0, at < corner.Apex ? (byte)(200 * (corner.Apex - at) / (corner.Apex - corner.Brakes)) : (byte)0);
            }
        var seconds = new float[steps + 1];
        for (var i = 1; i <= steps; i++) seconds[i] = seconds[i - 1] + (length / steps * 2 / (speed[i] + speed[i - 1]));
        for (var i = 0; i <= steps; i++) gear[i] = (sbyte)Math.Clamp((int)(speed[i] / 12), 1, 6);
        return new TargetLap(length, seconds, throttle, brake, gear) { Source = TargetSource.LapFile, Driver = "Test Driver" };
    }
}
