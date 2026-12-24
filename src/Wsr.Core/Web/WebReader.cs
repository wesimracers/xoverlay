using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Wsr.Core.Web;

/// <summary>
/// One open page at the other end of a WebSocket. The race thread writes a letter, the network sends it: never both at
/// once, and neither waits for the other. A slow page gets fewer letters, never old ones. What a page sends is not read
/// at all, so it cannot ask for anything.
/// </summary>
/// <param name="only">The one overlay it shows; empty = all that are switched on.</param>
/// <param name="pictures">How many pictures it can see.</param>
internal sealed class WebReader(string only, int pictures) : IDisposable
{
    /// <summary>Seconds after which a page gets a letter even without news. After three such seconds of silence it knows that something is wrong.</summary>
    public const double SignOfLife = 1;
    private const int HeaderRoom = 10;
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(SignOfLife), Patience = TimeSpan.FromSeconds(10);
    private readonly ArrayBufferWriter<byte> _letter = new(2048);
    private readonly Utf8JsonWriter _json = new(Stream.Null, new JsonWriterOptions { SkipValidation = true });
    private readonly SemaphoreSlim _written = new(0);
    private volatile bool _onItsWay;

    public string Only { get; } = only;
    /// <summary>Which version of each picture it has.</summary>
    public long[] Seen { get; } = new long[pictures];
    /// <summary>The settings it was told about.</summary>
    public int Edition { get; private set; } = -1;
    public double LastLetter { get; private set; } = double.NegativeInfinity;

    /// <summary>The last letter has gone out: the race thread may write the next one.</summary>
    public bool Free => !_onItsWay;

    public void StartOver(int edition)
    {
        Edition = edition;
        Array.Clear(Seen);
    }

    /// <summary>A new letter, a JSON object: write its members, then <see cref="Post"/> it.</summary>
    public Utf8JsonWriter Begin()
    {
        _letter.ResetWrittenCount();
        _letter.GetSpan(HeaderRoom);
        _letter.Advance(HeaderRoom);
        _json.Reset(_letter);
        _json.WriteStartObject();
        return _json;
    }

    public void Post(double clock)
    {
        _json.WriteEndObject();
        _json.Flush();
        LastLetter = clock;
        _onItsWay = true;
        _written.Release();
    }

    /// <summary>Sends the next letter. False when there was none for a second.</summary>
    /// <exception cref="TimeoutException">The page takes nothing any more, for example a phone that fell asleep.</exception>
    public async Task<bool> SendAsync(Stream stream, CancellationToken stop)
    {
        if (!await _written.WaitAsync(Quiet, stop).ConfigureAwait(false)) return false;
        await stream.WriteAsync(Framed(_letter.WrittenMemory), stop).AsTask().WaitAsync(Patience, stop).ConfigureAwait(false);
        _onItsWay = false;
        return true;
    }

    /// <summary>On the race thread, which may still have been about to write.</summary>
    public void Dispose()
    {
        _written.Dispose();
        _json.Dispose();
    }

    /// <summary>The last words to a page that goes on without us.</summary>
    public static async Task SayAsync(Stream stream, ReadOnlyMemory<byte> text)
    {
        var letter = new byte[HeaderRoom + text.Length];
        text.Span.CopyTo(letter.AsSpan(HeaderRoom));
        await stream.WriteAsync(Framed(letter)).AsTask().WaitAsync(Quiet).ConfigureAwait(false);
    }

    /// <summary>Puts the head of a text message (RFC 6455, 5.2) right before the text. It takes 2, 4 or 10 bytes.</summary>
    private static ReadOnlyMemory<byte> Framed(ReadOnlyMemory<byte> letter)
    {
        const byte wholeText = 0x81, twoBytes = 126, eightBytes = 127;
        var length = letter.Length - HeaderRoom;
        var start = length < twoBytes ? 8 : length <= ushort.MaxValue ? 6 : 0;
        var head = MemoryMarshal.AsMemory(letter)[start..HeaderRoom].Span;
        head[0] = wholeText;
        head[1] = start switch { 8 => (byte)length, 6 => twoBytes, _ => eightBytes };
        if (start == 6) BinaryPrimitives.WriteUInt16BigEndian(head[2..], (ushort)length);
        else if (start == 0) BinaryPrimitives.WriteUInt64BigEndian(head[2..], (ulong)length);
        return letter[start..];
    }
}
