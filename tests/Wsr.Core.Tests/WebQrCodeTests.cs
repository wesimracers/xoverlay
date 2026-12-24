using System.Text;
using Wsr.Core.Web;

namespace Wsr.Core.Tests;

public sealed class WebQrCodeTests
{
    [Fact]
    public void Every_address_reads_back_as_it_was_written()
    {
        foreach (var length in (int[])[1, 17, 18, 32, 33, 43, 53, 54, 78, 79, 105, 106])
        {
            var text = "http://192.168.178.120:8765/wall/k7qm2xh9pd"[..Math.Min(length, 43)].PadRight(length, 'z');
            Assert.Equal(text, Read(new QrCode(text)));
        }
        Assert.Equal(29, new QrCode("http://192.168.178.120:8765/wall/k7qm2xh9pd").Size);
        Assert.Throws<ArgumentException>(() => new QrCode(new string('x', 107)));
    }

    /// <summary>Reads a code the way a phone does: mask first, then the bits in their zigzag, then the check for damage.</summary>
    private static string Read(QrCode code)
    {
        var size = code.Size;
        Assert.True(IsCorner(code, 0, 0) && IsCorner(code, size - 7, 0) && IsCorner(code, 0, size - 7));
        int bits = 0, twin = 0;
        for (var i = 0; i < 15; i++)
        {
            var (x, y) = i switch { < 6 => (8, i), 6 => (8, 7), 7 => (8, 8), 8 => (7, 8), _ => (14 - i, 8) };
            if (code[x, y]) bits |= 1 << i;
            var (x2, y2) = i < 8 ? (size - 1 - i, 8) : (8, size - 15 + i);
            if (code[x2, y2]) twin |= 1 << i;
        }
        Assert.Equal(bits, twin);
        bits ^= 0x5412;
        Assert.Equal(0b01, bits >> 13);
        var mask = (bits >> 10) & 7;
        var words = new List<byte>();
        int word = 0, count = 0;
        for (int right = size - 1, turn = 0; right > 0; right -= 2, turn++)
        {
            if (right == 6) right = 5;
            for (var step = 0; step < size; step++)
            {
                var y = turn % 2 == 0 ? size - 1 - step : step;
                foreach (var x in (int[])[right, right - 1])
                {
                    if (IsFrame(size, x, y)) continue;
                    var dark = code[x, y] ^ Flips(mask, y, x);
                    word = (word << 1) | (dark ? 1 : 0);
                    if (++count % 8 != 0) continue;
                    words.Add((byte)word);
                    word = 0;
                }
            }
        }
        var (data, check) = size switch { 21 => (19, 7), 25 => (34, 10), 29 => (55, 15), 33 => (80, 20), _ => (108, 26) };
        Assert.Equal(data + check, words.Count);
        for (int i = 0, root = 1; i < check; i++, root = Double(root)) Assert.Equal(0, words.Aggregate(0, (sum, next) => Times(sum, root) ^ next));
        Assert.Equal(4, words[0] >> 4);
        var length = ((words[0] & 15) << 4) | (words[1] >> 4);
        return Encoding.UTF8.GetString([.. Enumerable.Range(1, length).Select(i => (byte)((words[i] << 4) | (words[i + 1] >> 4)))]);
    }

    private static bool IsCorner(QrCode code, int left, int top)
    {
        string[] rows = ["1111111", "1000001", "1011101", "1011101", "1011101", "1000001", "1111111"];
        for (var y = 0; y < 7; y++)
            for (var x = 0; x < 7; x++)
                if (code[left + x, top + y] != (rows[y][x] == '1')) return false;
        return true;
    }

    private static bool IsFrame(int size, int x, int y) =>
        x == 6 || y == 6 || (x < 9 && y < 9) || (x >= size - 8 && y < 9) || (x < 9 && y >= size - 8) || (size > 21 && Math.Abs(x - size + 7) <= 2 && Math.Abs(y - size + 7) <= 2);

    /// <summary>The eight patterns as the standard writes them, i = row and j = column.</summary>
    private static bool Flips(int mask, int i, int j) => 0 == mask switch
    {
        0 => (i + j) % 2, 1 => i % 2, 2 => j % 3, 3 => (i + j) % 3, 4 => ((i / 2) + (j / 3)) % 2, 5 => (i * j % 2) + (i * j % 3), 6 => ((i * j % 2) + (i * j % 3)) % 2, _ => ((i * j % 3) + ((i + j) % 2)) % 2,
    };

    private static int Double(int a) => a < 128 ? a * 2 : (a * 2) ^ 0x11D;

    private static int Times(int a, int b)
    {
        var sum = 0;
        for (var bit = 128; bit > 0; bit >>= 1) sum = Double(sum) ^ ((b & bit) != 0 ? a : 0);
        return sum;
    }
}
