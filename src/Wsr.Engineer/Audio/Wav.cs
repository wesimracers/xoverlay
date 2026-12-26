using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Wsr.Engineer.Audio;

/// <summary>Sound files: 16 bit, one channel. That is what Windows' voices give and what recognisers take.</summary>
public static class Wav
{
    internal const int HeaderLength = 44;

    public static byte[] Write(ReadOnlySpan<short> sound, int sampleRate)
    {
        var file = new byte[HeaderLength + (sound.Length * 2)];
        WriteHeader(file, sound.Length * 2, sampleRate);
        MemoryMarshal.AsBytes(sound).CopyTo(file.AsSpan(HeaderLength));
        return file;
    }

    /// <param name="bytes">Of the sound that follows.</param>
    internal static void WriteHeader(Span<byte> header, int bytes, int sampleRate)
    {
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], HeaderLength + bytes - 8);
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(header[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..], sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(header[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(header[34..], 16);
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[40..], bytes);
    }

    /// <summary>Goes through the parts of the file until it finds the sound. Anything but 16 bit mono is an error.</summary>
    public static (ReadOnlyMemory<byte> Pcm, int SampleRate) Read(ReadOnlyMemory<byte> file)
    {
        var bytes = file.Span;
        if (bytes.Length < 12 || !bytes.StartsWith("RIFF"u8) || !bytes[8..].StartsWith("WAVE"u8)) throw new InvalidDataException("This is not a sound file.");
        var rate = 0;
        for (var at = 12; at + 8 <= bytes.Length;)
        {
            var name = bytes.Slice(at, 4);
            // A program that writes while it speaks does not know the length yet and writes 0 or the largest number.
            var length = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 4)..]);
            at += 8;
            if (name.SequenceEqual("data"u8))
            {
                if (rate == 0) break;
                var left = bytes.Length - at;
                return (file.Slice(at, (length == 0 || length > left ? left : (int)length) & ~1), rate);
            }
            if (length > bytes.Length - at) break;
            if (name.SequenceEqual("fmt "u8))
            {
                if (length < 16) break;
                var (channels, bits) = (BinaryPrimitives.ReadInt16LittleEndian(bytes[(at + 2)..]), BinaryPrimitives.ReadInt16LittleEndian(bytes[(at + 14)..]));
                rate = BinaryPrimitives.ReadInt32LittleEndian(bytes[(at + 4)..]);
                if (channels != 1 || bits != 16 || rate is < 8000 or > 192000) throw new InvalidDataException($"Sound with {channels} channels, {bits} bit, {rate} Hz is not supported.");
            }
            at += (int)length + (int)(length & 1);
        }
        throw new InvalidDataException("The sound file is damaged.");
    }
}
