using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Model;

namespace Wsr.Core.Recording;

/// <summary>What a piece of a recording holds.</summary>
internal enum PartKind : byte { None, About, Info, Inputs, Learned, Events, Frames }

/// <summary>One piece of a recording. All pieces are deflated and stand in the order in which a replay needs them.</summary>
/// <param name="First">Number of the frame it begins with or from which it counts.</param>
/// <param name="Clock">Our clock and the session time at its last frame. Only frames have them.</param>
internal sealed record Part(PartKind Kind, long First, double Clock, double SessionTime, ReadOnlyMemory<byte> Bytes);

/// <summary>Where a piece lies in the file.</summary>
internal readonly record struct PartPlace(PartKind Kind, long First, double Clock, double SessionTime, long At, int Length)
{
    public long End => At + Length;
}

/// <summary>When a recording was made, by which version and of which session: one file holds one.</summary>
/// <param name="Clock">Our steady clock at <paramref name="At"/>.</param>
/// <param name="SessionId">That of all its frames, see <see cref="Frame.SessionId"/>.</param>
public sealed record RecordingAbout(string App, DateTimeOffset At, double Clock, Sim Sim, long SessionId)
{
    public static string ThisApp { get; } = $"{typeof(RecordingAbout).Assembly.GetName().Version?.ToString(3)}";
}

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
    /// <param name="from">Where a piece begins, 0 = the first one.</param>
    public static List<PartPlace> Parts(Stream file, long from = 0) => [.. Walk(file, from)];

    private static IEnumerable<PartPlace> Walk(Stream file, long from)
    {
        var head = new byte[HeadSize];
        file.Position = from;
        if (from == 0 && (file.ReadAtLeast(head.AsSpan(0, Mark.Length), Mark.Length, throwOnEndOfStream: false) < Mark.Length || !head.AsSpan(0, Mark.Length).SequenceEqual(Mark)))
            throw new InvalidDataException("This is not a recording of wesimracers, or it was made by a newer version.");
        while (file.ReadAtLeast(head, HeadSize, throwOnEndOfStream: false) == HeadSize)
        {
            var part = new PartPlace((PartKind)head[0], BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(1)), BinaryPrimitives.ReadDoubleLittleEndian(head.AsSpan(9)),
                BinaryPrimitives.ReadDoubleLittleEndian(head.AsSpan(17)), file.Position, BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(25)));
            if (part.Kind is PartKind.None or > PartKind.Frames || part.Length < 0 || part.End > file.Length) yield break;
            yield return part;
            file.Position = part.End;
        }
    }

    /// <summary>The facts as they were at the beginning: a long recording is not looked through only to see that it is about something else. Null when there are none.</summary>
    public static RaceInfo? FirstFacts(Stream file) =>
        Walk(file, 0).FirstOrDefault(part => part.Kind == PartKind.Info) is { Length: > 0 } first ? ValueOf(Read(file, first), RecordingJson.Default.RaceInfo) : null;

    /// <summary>Lets Windows bring all of a file into memory: whoever plays it on the race thread must not wait for a disk.</summary>
    public static void Warm(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0, FileOptions.SequentialScan);
        var block = new byte[1 << 20];
        while (file.Read(block) > 0)
        {
        }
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

    public static Part Text<T>(PartKind kind, long first, T value, JsonTypeInfo<T> type) => Text(kind, first, JsonSerializer.SerializeToUtf8Bytes(value, type));

    public static T ValueOf<T>(Part part, JsonTypeInfo<T> type) => JsonSerializer.Deserialize(TextOf(part), type) ?? throw new InvalidDataException("An empty text.");

    /// <summary>What reading a damaged piece can end in.</summary>
    public static bool IsDamage(Exception error) => error is InvalidDataException or JsonException or FormatException or IndexOutOfRangeException or ArgumentException or EndOfStreamException;
}

/// <summary>A document from the knowledge store that the race state had at hand, as it was.</summary>
internal sealed record LearnedText(string Topic, Sim Sim, string Track, string Car, JsonElement Document);

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, UseStringEnumConverter = true)]
[JsonSerializable(typeof(RecordingAbout))]
[JsonSerializable(typeof(RaceInfo))]
[JsonSerializable(typeof(LearnedText))]
internal sealed partial class RecordingJson : JsonSerializerContext;
