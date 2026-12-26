using System.IO.Compression;
using System.Text;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Games.Lmu;
using Wsr.Core.Games.RFactor2;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Tests;

/// <summary>A game out of a file: what tools/look-at-game.ps1 or the switch "Debug" has written beside a real one goes into our reader as if it ran here.</summary>
internal sealed class LookStage : IDisposable
{
    private readonly BinaryReader _from;
    private readonly Memory[] _blocks;

    public LookStage(string file, ICarLibrary cars)
    {
        _from = new BinaryReader(new GZipStream(File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), CompressionMode.Decompress), Encoding.UTF8);
        (Title, Block) = (_from.ReadString(), new byte[_from.ReadInt32()]);
        // "wsr-look 1 iracing", or the names of the blocks, with their sizes where there are several.
        var (names, place) = (Title.Split(' ')[2..], 0);
        _blocks = [.. names.Select(name =>
        {
            var size = name.Contains(':', StringComparison.Ordinal) ? int.Parse(name.Split(':')[1]) : Block.Length;
            return new Memory(Block, (place += size) - size, size);
        })];
        Reader = names[0] == "iracing" ? new IRacingReader(_blocks[0], cars, RunAtOnce.Instance)
            : _blocks.Length > 1 ? new RFactor2Reader(_blocks[0], _blocks[1], _blocks[2], () => Clock, cars)
            : new LmuReader(_blocks[0], new Memory([], 0, 0), RunAtOnce.Instance, () => Clock, null, null, cars);
    }

    public string Title { get; }
    /// <summary>The memory of the game as it is now.</summary>
    public byte[] Block { get; }
    public IGameReader Reader { get; }
    /// <summary>Seconds. The file begins at 100.</summary>
    public double Clock { get; private set; } = 100;

    /// <summary>Goes on to the next look. False at the end of the file, also where it breaks off because the app has fallen over.</summary>
    public bool Next()
    {
        try
        {
            while (true)
            {
                var (time, start, bytes) = (_from.ReadInt32(), _from.ReadInt32(), _from.ReadInt32());
                if (start < 0)
                {
                    Clock = 100 + (time / 1000.0);
                    return true;
                }
                _from.ReadBytes(bytes).CopyTo(Block, start);
            }
        }
        catch (Exception error) when (error is EndOfStreamException or InvalidDataException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _from.Dispose();
        Reader.Dispose();
    }

    private sealed class Memory(byte[] all, int start, int size) : IGameMemory
    {
        public bool IsOpen { get; private set; }
        public ReadOnlySpan<byte> Bytes => all.AsSpan(start, size);

        public bool TryOpen() => IsOpen = size > 0;

        public void Close() => IsOpen = false;

        public void Dispose() => Close();
    }
}
