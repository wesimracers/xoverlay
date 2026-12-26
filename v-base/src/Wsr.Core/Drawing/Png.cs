using System.Buffers.Binary;
using System.IO.Compression;

namespace Wsr.Core.Drawing;

/// <summary>Writes a surface as a PNG file: used for screenshots in tests, reports and the debug page.</summary>
public static class Png
{
    private static readonly uint[] CrcTable = MakeCrcTable();

    public static void Save(string path, Surface surface)
    {
        using var file = File.Create(path);
        Write(file, surface);
    }

    public static void Write(Stream target, Surface surface)
    {
        target.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, surface.Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], surface.Height);
        header[8] = 8;
        header[9] = 6;
        header[10] = header[11] = header[12] = 0;
        Chunk(target, "IHDR"u8, header);
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var line = new byte[1 + (surface.Width * 4)];
            for (var y = 0; y < surface.Height; y++)
            {
                var row = surface.Row(y);
                for (var x = 0; x < row.Length; x++)
                {
                    var pixel = row[x];
                    uint alpha = pixel >> 24;
                    line[1 + (4 * x)] = Straight((pixel >> 16) & 255, alpha);
                    line[2 + (4 * x)] = Straight((pixel >> 8) & 255, alpha);
                    line[3 + (4 * x)] = Straight(pixel & 255, alpha);
                    line[4 + (4 * x)] = (byte)alpha;
                }
                zip.Write(line);
            }
        }
        Chunk(target, "IDAT"u8, packed.GetBuffer().AsSpan(0, (int)packed.Length));
        Chunk(target, "IEND"u8, default);
    }

    private static byte Straight(uint value, uint alpha) => alpha is 0 or 255 ? (byte)value : (byte)Math.Min(255, ((value * 255) + (alpha / 2)) / alpha);

    private static void Chunk(Stream target, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        target.Write(number);
        target.Write(type);
        target.Write(data);
        var crc = Crc(Crc(0xFFFFFFFF, type), data) ^ 0xFFFFFFFF;
        BinaryPrimitives.WriteUInt32BigEndian(number, crc);
        target.Write(number);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var value in data) crc = CrcTable[(crc ^ value) & 255] ^ (crc >> 8);
        return crc;
    }

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
