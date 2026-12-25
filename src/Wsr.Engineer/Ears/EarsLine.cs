using System.Buffers.Binary;
using System.Text;

namespace Wsr.Engineer.Ears;

/// <summary>What the app and its helper say to each other: one letter, a length, and so many bytes.</summary>
public static class EarsLine
{
    /// <summary>From the helper, once: it can hear now, one of its files is not right (which one), or it cannot use them (why).</summary>
    public const byte Ready = (byte)'r', Damaged = (byte)'d', Broken = (byte)'b';
    /// <summary>A question: the two letters of the language that he usually speaks, and the sound (16 bit, one channel, <see cref="LocalEars.Rate"/>). And what it says, see <see cref="Pack"/>.</summary>
    public const byte Sound = (byte)'s', Text = (byte)'t';
    private const int Head = 5, Most = 8 << 20;

    /// <summary>What was heard: how certain that is, 0 to 1 as a number of four bytes, the text, and in a line of its own what it may have been instead, if there is a second guess.</summary>
    public static byte[] Pack(float certainty, string text, string other)
    {
        var words = other.Length > 0 ? $"{text}\n{other}" : text;
        var content = new byte[sizeof(float) + Encoding.UTF8.GetByteCount(words)];
        BinaryPrimitives.WriteSingleLittleEndian(content, certainty);
        Encoding.UTF8.GetBytes(words, content.AsSpan(sizeof(float)));
        return content;
    }

    public static (float Certainty, string Text, string Other) Unpack(ReadOnlySpan<byte> content)
    {
        var words = Encoding.UTF8.GetString(content[sizeof(float)..]).Split('\n');
        return (BinaryPrimitives.ReadSingleLittleEndian(content), words[0].Trim(), words.Length > 1 ? words[1].Trim() : "");
    }

    public static void Write(Stream to, byte kind, ReadOnlySpan<byte> content)
    {
        Span<byte> head = stackalloc byte[Head];
        head[0] = kind;
        BinaryPrimitives.WriteInt32LittleEndian(head[1..], content.Length);
        to.Write(head);
        to.Write(content);
        to.Flush();
    }

    /// <returns>Null when the other side is gone, or says something that nobody understands.</returns>
    public static (byte Kind, byte[] Content)? Read(Stream from)
    {
        Span<byte> head = stackalloc byte[Head];
        if (from.ReadAtLeast(head, Head, throwOnEndOfStream: false) < Head || BinaryPrimitives.ReadInt32LittleEndian(head[1..]) is not (>= 0 and <= Most and var length)) return null;
        var content = new byte[length];
        return from.ReadAtLeast(content, length, throwOnEndOfStream: false) < length ? null : (head[0], content);
    }
}
