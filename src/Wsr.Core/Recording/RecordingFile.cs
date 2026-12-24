using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Recording;

/// <summary>What a piece of a recording holds.</summary>
internal enum PartKind : byte { None, About, Info, Inputs, Learned, Events, Frames }

/// <summary>One piece of a recording. All pieces are deflated and stand in the order in which a replay needs them.</summary>
/// <param name="First">Number of the frame it begins with or from which it counts.</param>
/// <param name="Clock">Our clock and the session time at its last frame. Only frames have them.</param>
internal sealed record Part(PartKind Kind, long First, double Clock, double SessionTime, ReadOnlyMemory<byte> Bytes);

/// <summary>Where a piece lies in the file.</summary>
internal readonly record struct PartPlace(PartKind Kind, long First, double Clock, double SessionTime, long At, int Length);

/// <summary>When a recording was made and by which version.</summary>
/// <param name="Clock">Our steady clock at <paramref name="At"/>.</param>
public sealed record RecordingAbout(string App, DateTimeOffset At, double Clock, Sim Sim);

/// <summary>
/// The file: eight letters, then one piece after the other, each with its length in front. Nothing at the end is needed, so
/// after a crash everything written so far can be read; a piece that is cut off is left out.
/// </summary>
internal static class RecordingFile
{
    public const string Ending = ".wsr";
    private const int HeadSize = 29;
    private static ReadOnlySpan<byte> Mark => "WSR-REC1"u8;

    public static void Begin(Stream file) => file.Write(Mark);

    public static void Write(Stream file, Part part)
    {
        Span<byte> head = stackalloc byte[HeadSize];
        head[0] = (byte)part.Kind;
        BinaryPrimitives.WriteInt64LittleEndian(head[1..], part.First);
        BinaryPrimitives.WriteDoubleLittleEndian(head[9..], part.Clock);
        BinaryPrimitives.WriteDoubleLittleEndian(head[17..], part.SessionTime);
        BinaryPrimitives.WriteInt32LittleEndian(head[25..], part.Bytes.Length);
        file.Write(head);
        file.Write(part.Bytes.Span);
    }

    /// <summary>All whole pieces of a file, without reading what is in them.</summary>
    public static List<PartPlace> Parts(Stream file)
    {
        Span<byte> head = stackalloc byte[HeadSize];
        file.Position = 0;
        if (file.ReadAtLeast(head[..Mark.Length], Mark.Length, throwOnEndOfStream: false) < Mark.Length || !head[..Mark.Length].SequenceEqual(Mark))
            throw new InvalidDataException("This is not a recording of wesimracers, or it was made by a newer version.");
        var parts = new List<PartPlace>();
        while (file.ReadAtLeast(head, HeadSize, throwOnEndOfStream: false) == HeadSize)
        {
            var part = new PartPlace((PartKind)head[0], BinaryPrimitives.ReadInt64LittleEndian(head[1..]), BinaryPrimitives.ReadDoubleLittleEndian(head[9..]),
                BinaryPrimitives.ReadDoubleLittleEndian(head[17..]), file.Position, BinaryPrimitives.ReadInt32LittleEndian(head[25..]));
            if (part.Kind is PartKind.None or > PartKind.Frames || part.Length < 0 || part.At + part.Length > file.Length) break;
            parts.Add(part);
            file.Position = part.At + part.Length;
        }
        return parts;
    }

    public static Part Read(Stream file, PartPlace place)
    {
        var bytes = new byte[place.Length];
        file.Position = place.At;
        file.ReadExactly(bytes);
        return new Part(place.Kind, place.First, place.Clock, place.SessionTime, bytes);
    }

    public static Part Text(PartKind kind, long first, byte[] json)
    {
        var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.SmallestSize, leaveOpen: true)) zip.Write(json);
        return new Part(kind, first, 0, 0, packed.ToArray());
    }

    public static byte[] TextOf(Part part)
    {
        using var zip = new ZLibStream(new MemoryStream(part.Bytes.ToArray()), CompressionMode.Decompress);
        var plain = new MemoryStream();
        zip.CopyTo(plain);
        return plain.ToArray();
    }
}

/// <summary>What people put into the race state besides the frames of the game. A replay needs it to come to the same results.</summary>
internal sealed record RaceInputs(RaceSettings Settings, IReadOnlyList<Order> Orders, IReadOnlyList<RainPoint> Forecast)
{
    public static RaceInputs Of(RaceState race) => new(race.Settings, [.. race.Orders.Open], race.Weather.Forecast);

    /// <summary>Compares without allocating: it runs with every frame.</summary>
    public bool Are(RaceState race)
    {
        var open = race.Orders.Open;
        if (!ReferenceEquals(Settings, race.Settings) || !ReferenceEquals(Forecast, race.Weather.Forecast) || Orders.Count != open.Count) return false;
        for (var i = 0; i < open.Count; i++)
            if (!ReferenceEquals(Orders[i], open[i])) return false;
        return true;
    }

    /// <param name="before">What was given to the race state last.</param>
    public void GiveTo(RaceState race, RaceInputs? before)
    {
        race.Settings = Settings;
        if (before is null ? Forecast.Count > 0 : !Forecast.SequenceEqual(before.Forecast)) race.Weather.Take(Forecast);
        foreach (var gone in race.Orders.Open.Except(Orders).ToList()) race.Orders.Remove(gone);
        foreach (var added in Orders.Except(race.Orders.Open).ToList()) race.Orders.Add(added);
    }
}

/// <summary>A document from the knowledge store that the race state had at hand, as it was.</summary>
internal sealed record LearnedText(string Topic, Sim Sim, string Track, string Car, JsonElement Document);

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, UseStringEnumConverter = true, IncludeFields = true)]
[JsonSerializable(typeof(RecordingAbout))]
[JsonSerializable(typeof(RaceInfo))]
[JsonSerializable(typeof(RaceInputs))]
[JsonSerializable(typeof(LearnedText))]
[JsonSerializable(typeof(List<RaceEvent>))]
internal sealed partial class RecordingJson : JsonSerializerContext;
