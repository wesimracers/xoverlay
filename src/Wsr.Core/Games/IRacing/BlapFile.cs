using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Wsr.Core.Race;

namespace Wsr.Core.Games.IRacing;

/// <summary>
/// iRacing's best-lap file (.blap): the lap behind its delta bar, written by the game and also what coaching services put beside
/// their setups. Nobody has described it; this was worked out from three files, whose sectors add up to the lap time to the
/// thousandth. Little endian. A head with who, car, track and versions; the lap time; for every sector 32 bytes (from and until
/// in metres, number of rows, metres between them, ..., seconds); then the rows, one about every two metres, 28 bytes each:
/// seconds since the sector began, metres to the left of the middle of the road, heading, pitch, roll, 4 bytes that were
/// always 0, then throttle, brake, clutch and gear + 1 as bytes.
/// </summary>
public static class BlapFile
{
    private const int NameAt = 16, CarAt = 144, TrackAt = 1342, BuildAt = 1406, LapTimeAt = 1460, SectorCountAt = 1468, SectorsAt = 1472, SectorBytes = 32, RowBytes = 28;
    private const int MostSectors = 64, MostRows = 60_000;

    /// <param name="Car">The game's name of the car's folder: "porsche9922cup".</param>
    /// <param name="Track">The same for the track: "interlagos gp".</param>
    public sealed record Head(string Driver, string Car, string Track, DateOnly? Build, float Time);

    /// <summary>What stands at the top, null when it is no such file or a kind we do not know.</summary>
    /// <param name="file">At least the first <see cref="HeadBytes"/> bytes.</param>
    public static Head? ReadHead(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeadBytes || !file.StartsWith("BLAP"u8) || BinaryPrimitives.ReadInt32LittleEndian(file[4..]) != 3) return null;
        var time = BinaryPrimitives.ReadSingleLittleEndian(file[LapTimeAt..]);
        var build = DateOnly.TryParseExact(Text(file, BuildAt, 10), "yyyy.MM.dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : (DateOnly?)null;
        return time is > 5 and < 3600 ? new Head(Text(file, NameAt, 64), Text(file, CarAt, 64), Text(file, TrackAt, 64).Replace('\\', ' '), build, time) : null;
    }

    public const int HeadBytes = SectorsAt;

    /// <summary>The whole lap, null when the file is broken: then nothing of it can be trusted.</summary>
    public static (Head Head, TargetLap Lap)? Read(ReadOnlySpan<byte> file)
    {
        if (ReadHead(file) is not { } head) return null;
        var sectors = BinaryPrimitives.ReadInt32LittleEndian(file[SectorCountAt..]);
        if (sectors is < 1 or > MostSectors || file.Length < SectorsAt + (sectors * SectorBytes)) return null;
        var rows = file[(SectorsAt + (sectors * SectorBytes))..];
        var (metres, seconds, lines) = (new List<float>(4096), new List<float>(4096), new List<int>(4096));
        float began = 0, until = 0;
        for (var (sector, first) = (0, 0); sector < sectors; sector++)
        {
            var about = file.Slice(SectorsAt + (sector * SectorBytes), SectorBytes);
            var (from, to, count, takes) = (Number(about, 0), Number(about, 4), BinaryPrimitives.ReadInt32LittleEndian(about[8..]), Number(about, 24));
            if (!(MathF.Abs(from - until) < 1) || !(to > from) || !(takes > 0) || count < 2 || first + count > MostRows || rows.Length < (first + count) * RowBytes) return null;
            for (var row = 0; row < count; row++)
            {
                var time = Number(rows, (first + row) * RowBytes);
                if (!(time >= -0.1f && time <= takes + 0.1f)) return null;
                // The last row of a sector is the first of the next one.
                if (row == 0 && metres.Count > 0) continue;
                metres.Add(from + ((to - from) * row / (count - 1)));
                seconds.Add(Math.Max(seconds.Count > 0 ? seconds[^1] : 0, began + time));
                lines.Add(first + row);
            }
            (began, until, first) = (began + takes, to, first + count);
        }
        return MathF.Abs(began - head.Time) < 0.05f ? (head, InSteps(rows, metres, seconds, lines, until, head)) : null;
    }

    /// <summary>The rows of the sectors lie a little closer or farther apart: put onto one ruler.</summary>
    private static TargetLap InSteps(ReadOnlySpan<byte> rows, List<float> metres, List<float> seconds, List<int> lines, float length, Head head)
    {
        var steps = (int)MathF.Round(length / TargetLap.Step);
        var (time, throttle, brake, gear, side) = (new float[steps + 1], new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1], new float[steps + 1]);
        sbyte engaged = 1;
        for (var (step, row) = (0, 0); step <= steps; step++)
        {
            var at = length * step / steps;
            while (row < metres.Count - 2 && metres[row + 1] < at) row++;
            var share = Math.Clamp((at - metres[row]) / (metres[row + 1] - metres[row]), 0, 1);
            time[step] = seconds[row] + (share * (seconds[row + 1] - seconds[row]));
            var (before, after) = (lines[row] * RowBytes, lines[row + 1] * RowBytes);
            side[step] = Number(rows, before + 4) + (share * (Number(rows, after + 4) - Number(rows, before + 4)));
            var pedals = (share < 0.5f ? before : after) + 24;
            (throttle[step], brake[step]) = (rows[pedals], rows[pedals + 1]);
            // Between two gears the file says neutral for a moment.
            if (rows[pedals + 3] is > 1 and < 20 and var known) engaged = (sbyte)(known - 1);
            gear[step] = engaged;
        }
        (time[0], time[^1]) = (0, head.Time);
        return new TargetLap(length, time, throttle, brake, gear) { Source = TargetSource.LapFile, Driver = head.Driver, Build = head.Build, Side = side };
    }

    private static float Number(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadSingleLittleEndian(bytes[at..]);

    private static string Text(ReadOnlySpan<byte> file, int at, int most)
    {
        var text = file.Slice(at, most);
        var end = text.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? text : text[..end]);
    }
}
