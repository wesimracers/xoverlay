using System.Buffers.Binary;
using System.Text;
using Wsr.Core.Knowledge;
using Wsr.Core.Race;

namespace Wsr.Core.Games.IRacing;

/// <summary>
/// iRacing's best-lap file (.blap): the lap behind its delta bar, written by the game and also what coaching services put beside
/// their setups. Nobody has described it; this was worked out from three files, whose sectors add up to the lap time to the
/// thousandth. Little endian. A head with who, car, track and versions; the lap time; for every sector 32 bytes (from and until
/// in metres, number of rows, metres between them, ..., seconds); then the rows, one about every two metres, 28 bytes each:
/// seconds since the sector began, metres to the left of the middle of the road, heading, pitch, roll, 4 bytes that were
/// always 0, then throttle, brake, clutch and gear + 1 as bytes.
/// The metres are those of the middle of the road, not those the car has driven: see <see cref="SpeedOf"/>.
/// </summary>
public static class BlapFile
{
    private const int VersionAt = 4, DriverIdAt = 12, NameAt = 16, CarAt = 144, TrackAt = 1342, BuildAt = 1406, LapTimeAt = 1460, RowVersionAt = 1464, SectorCountAt = 1468, SectorsAt = 1472, SectorBytes = 32, RowBytes = 28;
    private const int Version = 3;
    private const int MostSectors = 64, MostRows = 60_000;
    /// <summary>Metres. The longest road there is has 25 km.</summary>
    private const float Farthest = 100_000;

    /// <param name="Car">The game's name of the car, see <see cref="Model.PlayerCarInfo.Path"/>: "porsche9922cup", "stockcars toyotacamry2022".</param>
    /// <param name="Track">The same for the track, see <see cref="Model.TrackInfo.Path"/>: "interlagos gp".</param>
    /// <param name="DriverId">His number at iRacing. Only to be compared with the driver's own, never kept or logged.</param>
    public sealed record Head(string Driver, long DriverId, string Car, string Track, DateOnly? Build, float Time);

    /// <summary>What stands at the top, null when it is no such file or a kind we do not know.</summary>
    /// <param name="file">At least the first <see cref="HeadBytes"/> bytes.</param>
    public static Head? ReadHead(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeadBytes || !file.StartsWith("BLAP"u8) || BinaryPrimitives.ReadInt32LittleEndian(file[VersionAt..]) != Version || BinaryPrimitives.ReadInt32LittleEndian(file[RowVersionAt..]) != Version) return null;
        var time = BinaryPrimitives.ReadSingleLittleEndian(file[LapTimeAt..]);
        var driver = BinaryPrimitives.ReadInt32LittleEndian(file[DriverIdAt..]);
        return time is > 5 and < 3600 ? new Head(Text(file, NameAt, 64), driver, NameOf(Text(file, CarAt, 64)), NameOf(Text(file, TrackAt, 64)), GameUpdate.DayOf(Text(file, BuildAt, 10)), time) : null;

        // Two folders in one another, where the session text has a space.
        static string NameOf(string path) => path.Replace('\\', ' ').Trim();
    }

    public const int HeadBytes = SectorsAt;

    /// <summary>With so many bytes from the beginning <see cref="LengthOf"/> always has an answer.</summary>
    public const int SureBytes = SectorsAt + (MostSectors * SectorBytes);

    /// <summary>How long the whole file must be. A shorter one is still being written, or was never finished. -1 when that cannot be told.</summary>
    public static long LengthOf(ReadOnlySpan<byte> start)
    {
        var sectors = start.Length < HeadBytes ? 0 : BinaryPrimitives.ReadInt32LittleEndian(start[SectorCountAt..]);
        if (sectors is < 1 or > MostSectors || start.Length < SectorsAt + (sectors * SectorBytes)) return -1;
        long rows = 0;
        for (var sector = 0; sector < sectors; sector++) rows += Math.Max(0, BinaryPrimitives.ReadInt32LittleEndian(start[(SectorsAt + (sector * SectorBytes) + 8)..]));
        return SectorsAt + (sectors * SectorBytes) + (rows * RowBytes);
    }

    /// <summary>The whole lap, null when the file is broken: then nothing of it can be trusted.</summary>
    /// <param name="driverId">Of the driver who sits here. A lap of anybody else counts as bought.</param>
    public static (Head Head, TargetLap Lap)? Read(ReadOnlySpan<byte> file, long driverId = 0)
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
            if (!(MathF.Abs(from - until) < 1) || !(to > from && to < Farthest) || !(takes > 0) || count < 2 || count > MostRows - first || rows.Length < (first + count) * RowBytes) return null;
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
        return MathF.Abs(began - head.Time) < 0.05f && rows.Length == (lines[^1] + 1) * RowBytes ? (head, InSteps(rows, metres, seconds, lines, until, head, head.DriverId == driverId)) : null;
    }

    /// <summary>The rows of the sectors lie a little closer or farther apart: put onto one ruler.</summary>
    private static TargetLap InSteps(ReadOnlySpan<byte> rows, List<float> metres, List<float> seconds, List<int> lines, float length, Head head, bool isOwn)
    {
        var steps = TargetLap.StepsFor(length);
        var (time, throttle, brake, gear, side, heading) = (new float[steps + 1], new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1], new float[steps + 1], new float[steps + 1]);
        sbyte engaged = 1;
        for (var (step, row) = (0, 0); step <= steps; step++)
        {
            var at = length * step / steps;
            while (row < metres.Count - 2 && metres[row + 1] < at) row++;
            var share = Math.Clamp((at - metres[row]) / (metres[row + 1] - metres[row]), 0, 1);
            time[step] = seconds[row] + (share * (seconds[row + 1] - seconds[row]));
            var (before, after) = (lines[row] * RowBytes, lines[row + 1] * RowBytes);
            side[step] = Number(rows, before + 4) + (share * (Number(rows, after + 4) - Number(rows, before + 4)));
            heading[step] = Number(rows, before + 8) + (share * MathF.IEEERemainder(Number(rows, after + 8) - Number(rows, before + 8), MathF.Tau));
            var pedals = (share < 0.5f ? before : after) + 24;
            (throttle[step], brake[step]) = (rows[pedals], rows[pedals + 1]);
            // Between two gears the file says neutral for a moment.
            if (rows[pedals + 3] is > 1 and < 20 and var known) engaged = (sbyte)(known - 1);
            gear[step] = engaged;
        }
        (time[0], time[^1]) = (0, head.Time);
        return new TargetLap(length, time, throttle, brake, gear)
        {
            // Source = isOwn ? TargetSource.OwnBest : TargetSource.LapFile, Bought = !isOwn, Driver = head.Driver, Build = head.Build, Speed = SpeedOf(length / steps, time, side, heading), Turns = TurnsOf(time, heading),  // 261226-134130 CLA
            Source = isOwn ? TargetSource.OwnBest : TargetSource.LapFile, Bought = !isOwn, Driver = head.Driver, Build = head.Build, Speed = SpeedOf(length / steps, time, side, heading), Yaw = YawOf(time, heading),  // 261226-134130 CLA
        };
    }

    /// <summary>
    /// What the speedometer showed. The way is measured along the middle of the road, and on the inside of a bend a car has less
    /// to drive: in hairpins that is up to a tenth. The bend of the road comes out of the heading of the car and how it moves
    /// across the road.
    /// </summary>
    private static float[] SpeedOf(float step, float[] time, float[] side, float[] heading)
    {
        // Steps to both sides: hands tremble, the road does not.
        const int bend = 7, across = 2;
        var speed = new float[time.Length];
        for (var i = 0; i < speed.Length; i++)
        {
            var (from, to) = Around(i, bend);
            var turns = MathF.IEEERemainder(heading[to] - heading[from], MathF.Tau) - MathF.Atan(Across(to)) + MathF.Atan(Across(from));
            var along = 1 - (turns / ((to - from) * step) * side[i]);
            (from, to) = Around(i, 1);
            speed[i] = (to - from) * step / Math.Max(1e-4f, time[to] - time[from]) * MathF.Sqrt((along * along) + (Across(i) * Across(i)));
        }
        return speed;

        (int From, int To) Around(int i, int steps) => (Math.Max(0, i - steps), Math.Min(time.Length - 1, i + steps));

        // Metres to the left for every metre along the road.
        float Across(int i)
        {
            var (from, to) = Around(i, across);
            return (side[to] - side[from]) / ((to - from) * step);
        }
    }

    /// <summary>How quickly the heading changes. From row to row that jumps up and down: over a fifth of a second and five steps it is the line that the car has driven.</summary>
    // private static sbyte[] TurnsOf(float[] time, float[] heading)  // 261226-134130 CLA
    private static float[] YawOf(float[] time, float[] heading)  // 261226-134130 CLA
    {
        const float over = 0.2f;
        const int near = 2;
        // var (raw, turns) = (new float[time.Length], new sbyte[time.Length]);  // 261226-134130 CLA
        var (raw, yaw) = (new float[time.Length], new float[time.Length]);  // 261226-134130 CLA
        for (var i = 0; i < raw.Length; i++)
        {
            var (from, to) = (i, i);
            while (time[to] - time[from] < over && to - from < raw.Length - 1) (from, to) = (Math.Max(0, from - 1), Math.Min(raw.Length - 1, to + 1));
            raw[i] = MathF.IEEERemainder(heading[to] - heading[from], MathF.Tau) / Math.Max(over / 2, time[to] - time[from]);
        }
        // for (var i = 0; i < turns.Length; i++)  // 261226-134130 CLA
        for (var i = 0; i < yaw.Length; i++)  // 261226-134130 CLA
        {
            var (from, to) = (Math.Max(0, i - near), Math.Min(raw.Length - 1, i + near));
            var sum = 0f;
            for (var at = from; at <= to; at++) sum += raw[at];
            // turns[i] = TargetLap.TurnOf(sum / (to - from + 1));  // 261226-134130 CLA
            yaw[i] = sum / (to - from + 1);  // 261226-134130 CLA
        }
        // return turns;  // 261226-134130 CLA
        return yaw;  // 261226-134130 CLA
    }

    private static float Number(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadSingleLittleEndian(bytes[at..]);

    private static string Text(ReadOnlySpan<byte> file, int at, int most)
    {
        var text = file.Slice(at, most);
        var end = text.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? text : text[..end]);
    }
}
