using System.Runtime.InteropServices;
using Wsr.App.Native;

namespace Wsr.App.Clips;

/// <summary>Makes sound small (AAC, 160 kbit/s) with the encoder that is part of Windows. It takes a thousandth of one core.</summary>
internal sealed unsafe class SoundEncoder : IDisposable
{
    public const int Rate = 48000, Channels = 2;
    /// <summary>Moments in one piece, on both channels.</summary>
    public const int PerPiece = 1024;
    private const uint Begin = 0x10000000, First = 0x10000003, BytesPerSecond = 20000;
    private readonly PieceHandler _made;
    private readonly long _begin;
    private readonly uint _size;
    private nint _encoder;
    private long _given, _pieces;

    /// <param name="begin">When the first piece begins, in units of 100 nanoseconds. All others follow without a gap.</param>
    public SoundEncoder(long begin, PieceHandler made)
    {
        (_begin, _made) = (begin, made);
        nint input = 0, output = 0;
        try
        {
            _encoder = Com.Create(Film32.SoundEncoder, Film32.Transform);
            input = Kind(Film32.Pcm);
            Film32.Set(input, Film32.BytesPerStep, Channels * sizeof(short));
            Film32.Set(input, Film32.BytesPerSecond, Rate * Channels * sizeof(short));
            Com.Check(((delegate* unmanaged<nint, uint, nint, uint, int>)Com.Method(_encoder, 15))(_encoder, 0, input, 0));
            output = Kind(Film32.Aac);
            Film32.Set(output, Film32.BytesPerSecond, BytesPerSecond);
            Film32.Set(output, Film32.AacKind, 0);
            Com.Check(((delegate* unmanaged<nint, uint, nint, uint, int>)Com.Method(_encoder, 16))(_encoder, 0, output, 0));
            Film32.OutputInfo info;
            Com.Check(((delegate* unmanaged<nint, uint, Film32.OutputInfo*, int>)Com.Method(_encoder, 7))(_encoder, 0, &info));
            _size = Math.Max(info.Size, 4096);
            // Twelve bytes about other things stand before it.
            Com.Release(ref output);
            nint chosen;
            Com.Check(((delegate* unmanaged<nint, uint, nint*, int>)Com.Method(_encoder, 18))(_encoder, 0, &chosen));
            output = chosen;
            Setup = Film32.Bytes(output, Film32.UserData) is { Length: > 13 } about ? about[12..] : throw new ExternalException("The encoder for sound does not say how it works.");
            Com.Check(Film32.Tell(_encoder, Begin));
            Com.Check(Film32.Tell(_encoder, First));
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            Com.Release(ref output);
            Com.Release(ref input);
        }
    }

    /// <summary>What it says about itself, for the file.</summary>
    public byte[] Setup { get; } = [];

    private static nint Kind(in Guid what)
    {
        Com.Check(Film32.MFCreateMediaType(out var type));
        Film32.Set(type, Film32.MajorType, Film32.Audio);
        Film32.Set(type, Film32.SubType, what);
        Film32.Set(type, Film32.Bits, 16);
        Film32.Set(type, Film32.Rate, Rate);
        Film32.Set(type, Film32.Channels, Channels);
        return type;
    }

    /// <param name="sound"><see cref="PerPiece"/> moments of both channels.</param>
    public void Give(ReadOnlySpan<short> sound)
    {
        const long second = 10_000_000;
        nint buffer = 0, sample = 0;
        try
        {
            buffer = Film32.Buffer(MemoryMarshal.AsBytes(sound));
            sample = Film32.Sample(buffer, _begin + (_given++ * PerPiece * second / Rate), PerPiece * second / Rate);
            Com.Check(((delegate* unmanaged<nint, uint, nint, uint, int>)Com.Method(_encoder, 24))(_encoder, 0, sample, 0));
        }
        finally
        {
            Com.Release(ref sample);
            Com.Release(ref buffer);
        }
        while (Take())
        {
        }
    }

    /// <summary>What comes out is counted: the pieces follow each other without a gap, so every one has its place in time.</summary>
    private bool Take()
    {
        const long second = 10_000_000;
        nint buffer = 0;
        var piece = new Film32.OutputPiece();
        try
        {
            buffer = Film32.Empty(_size);
            piece.Sample = Film32.Sample(buffer, 0, 0);
            uint state;
            var result = ((delegate* unmanaged<nint, uint, uint, Film32.OutputPiece*, uint*, int>)Com.Method(_encoder, 25))(_encoder, 0, 1, &piece, &state);
            if (result == Film32.WantsMore) return false;
            Com.Check(result);
            var time = _begin + (_pieces++ * PerPiece * second / Rate);
            Film32.Read(piece.Sample, (data, _) => _made(data, time, true));
            return true;
        }
        finally
        {
            Com.Release(ref piece.Events);
            Com.Release(ref piece.Sample);
            Com.Release(ref buffer);
        }
    }

    public void Dispose() => Com.Release(ref _encoder);
}
