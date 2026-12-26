using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Clips;

namespace Wsr.App.Clips;

/// <summary>Gets a finished picture or piece of sound. It may not keep the bytes.</summary>
/// <param name="isKey">See <see cref="ClipPiece"/>.</param>
internal delegate void PieceHandler(ReadOnlySpan<byte> data, long time, bool isKey);

/// <summary>
/// The part of the graphics card that makes films. It is a machine of its own beside those that draw the game, so a game loses next to nothing. Without one there is no recording: the processor would have to do it, and that
/// belongs to the game.
/// </summary>
internal sealed unsafe class FilmEncoder : IDisposable
{
    private const uint TakeDevice = 2, Begin = 0x10000000, First = 0x10000003, End = 0x10000001;
    private readonly PieceHandler _made;
    private readonly List<string> _refused = [];
    private nint _manager, _encoder, _events;
    private byte[] _setup = [];

    /// <param name="made">Gets every finished picture, on the thread that calls <see cref="Pump"/>.</param>
    public FilmEncoder(ScreenCamera camera, uint perSecond, uint bitsPerSecond, PieceHandler made)
    {
        _made = made;
        var candidates = new List<nint>();
        try
        {
            Com.Check(Film32.MFCreateDXGIDeviceManager(out var token, out _manager));
            Com.Check(((delegate* unmanaged<nint, nint, uint, int>)Com.Method(_manager, 7))(_manager, camera.Device, token));
            foreach (var (candidate, name) in Candidates(camera.Maker))
            {
                if (Name.Length > 0 || !Try(candidate, name)) candidates.Add(candidate);
            }
            if (Name.Length == 0) throw new ExternalException(_refused.Count == 0 ? "This graphics card has no encoder for films, or its driver does not offer it to Windows." : $"The encoder of the graphics card does not start ({string.Join(", ", _refused)}).");
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            Com.Release(candidates);
        }

        bool Try(nint candidate, string name)
        {
            try
            {
                Use(candidate, camera, perSecond, bitsPerSecond);
                Name = name.Length > 0 ? name : "without a name";
                return true;
            }
            catch (ExternalException error)
            {
                // That of another card in this PC. The next one may be ours.
                _refused.Add($"{name}: 0x{error.HResult:X8}");
                Com.Release(ref _events);
                _encoder = 0;
                return false;
            }
        }
    }

    public string Name { get; private set; } = "";
    /// <summary>Settings that it did not take. The film is made all the same.</summary>
    public IReadOnlyList<string> Refused => _refused;
    /// <summary>So many pictures it takes now.</summary>
    public int Wants { get; private set; }
    /// <summary>So many it has and has not finished.</summary>
    public int InWork { get; private set; }

    /// <summary>All encoders in hardware, that of this card first.</summary>
    private static List<(nint Encoder, string Name)> Candidates(string maker)
    {
        const uint inHardware = 4, sorted = 0x40;
        Film32.FilmKind input = new() { Major = Film32.Video, Sub = Film32.Nv12 }, output = new() { Major = Film32.Video, Sub = Film32.H264 };
        List<(nint, string, bool)> found = [];
        Com.Check(Film32.MFTEnumEx(Film32.FilmEncoders, inHardware | sorted, input, output, out var all, out var count));
        for (var i = 0; i < count; i++)
        {
            var one = all[i];
            nint encoder;
            fixed (Guid* face = &Film32.Transform)
                if (((delegate* unmanaged<nint, Guid*, nint*, int>)Com.Method(one, 33))(one, face, &encoder) >= 0)
                    found.Add((encoder, Film32.Text(one, Film32.NameOfEncoder), Film32.Text(one, Film32.MakerOfEncoder).Contains(maker, StringComparison.OrdinalIgnoreCase)));
            Com.Release(ref one);
        }
        Film32.CoTaskMemFree((nint)all);
        return [.. found.OrderByDescending(static one => one.Item3).Select(static one => (one.Item1, one.Item2))];
    }

    private void Use(nint encoder, ScreenCamera camera, uint perSecond, uint bitsPerSecond)
    {
        _encoder = encoder;
        nint notes;
        Com.Check(((delegate* unmanaged<nint, nint*, int>)Com.Method(_encoder, 8))(_encoder, &notes));
        var isAsync = Film32.Number(notes, Film32.IsAsync) != 0;
        if (isAsync) Film32.Set(notes, Film32.UnlockAsync, 1);
        Com.Release(ref notes);
        if (!isAsync) throw new ExternalException("It is none of a graphics card.");
        Com.Check(Film32.Tell(_encoder, TakeDevice, _manager));
        // Some want to hear it before the kinds, some after them.
        var left = Settle(Wishes(perSecond, bitsPerSecond));
        // What comes out has to be said before what goes in.
        nint output = 0, input = 0;
        try
        {
            output = Kind(Film32.H264, camera, perSecond);
            Film32.Set(output, Film32.BitRate, bitsPerSecond);
            const uint main = 77, high = 100;
            Film32.Set(output, Film32.Profile, high);
            if (SetOutput(output) < 0)
            {
                Film32.Set(output, Film32.Profile, main);
                Com.Check(SetOutput(output));
            }
            input = Kind(Film32.Nv12, camera, perSecond);
            Com.Check(((delegate* unmanaged<nint, uint, nint, uint, int>)Com.Method(_encoder, 15))(_encoder, 0, input, 0));
        }
        finally
        {
            Com.Release(ref input);
            Com.Release(ref output);
        }
        foreach (var (_, _, name, error) in Settle(left)) _refused.Add($"{name}: 0x{error:X8}");
        _events = Com.Query(_encoder, Film32.Events);
        Com.Check(Film32.Tell(_encoder, Begin));
        Com.Check(Film32.Tell(_encoder, First));
    }

    private int SetOutput(nint kind) => ((delegate* unmanaged<nint, uint, nint, uint, int>)Com.Method(_encoder, 16))(_encoder, 0, kind, 0);

    private static nint Kind(in Guid what, ScreenCamera camera, uint perSecond)
    {
        const uint wholePictures = 2, ofTelevision = 1, curve = 5, primaries = 2, range = 2;
        Com.Check(Film32.MFCreateMediaType(out var type));
        Film32.Set(type, Film32.MajorType, Film32.Video);
        Film32.Set(type, Film32.SubType, what);
        Film32.Set(type, Film32.FrameSize, camera.Width, camera.Height);
        Film32.Set(type, Film32.FrameRate, perSecond, 1);
        Film32.Set(type, Film32.PixelShape, 1, 1);
        Film32.Set(type, Film32.Interlace, wholePictures);
        Film32.Set(type, Film32.Matrix, ofTelevision);
        Film32.Set(type, Film32.Curve, curve);
        Film32.Set(type, Film32.Primaries, primaries);
        Film32.Set(type, Film32.Range, range);
        return type;
    }

    /// <summary>A whole picture every second, so that the film can begin at any second, and none that builds on a later one.</summary>
    private static List<(Guid What, uint Value, string Name, int Error)> Wishes(uint perSecond, uint bitsPerSecond)
    {
        const uint withPeaks = 1;
        return
        [
            (Film32.RateControl, withPeaks, "rate control", 0), (Film32.MeanRate, bitsPerSecond, "mean rate", 0), (Film32.PeakRate, bitsPerSecond * 3 / 2, "peak rate", 0),
            (Film32.KeyEvery, perSecond, "key pictures", 0), (Film32.PicturesBetween, 0, "pictures between", 0),
        ];
    }

    /// <returns>What it did not take.</returns>
    private List<(Guid What, uint Value, string Name, int Error)> Settle(List<(Guid What, uint Value, string Name, int Error)> wishes)
    {
        const ushort number = 19;
        List<(Guid, uint, string, int)> refused = [];
        nint settings;
        try
        {
            settings = Com.Query(_encoder, Film32.Settings);
        }
        catch (ExternalException error)
        {
            return [.. wishes.Select(wish => wish with { Error = error.HResult })];
        }
        foreach (var (what, value, name, _) in wishes)
        {
            var id = what;
            var setting = new Film32.SettingValue { Kind = number, Value = value };
            if (((delegate* unmanaged<nint, Guid*, Film32.SettingValue*, int>)Com.Method(settings, 9))(settings, &id, &setting) is < 0 and var error) refused.Add((what, value, name, error));
        }
        Com.Release(ref settings);
        return refused;
    }

    /// <summary>Takes what is finished, and hears how many more it wants. Never waits.</summary>
    public void Pump()
    {
        const uint doNotWait = 1, wantsPicture = 601, hasPicture = 602;
        while (true)
        {
            nint happened;
            var result = ((delegate* unmanaged<nint, uint, nint*, int>)Com.Method(_events, 3))(_events, doNotWait, &happened);
            if (result == Film32.NoEventYet) return;
            Com.Check(result);
            uint kind;
            int state;
            ((delegate* unmanaged<nint, uint*, int>)Com.Method(happened, 33))(happened, &kind);
            ((delegate* unmanaged<nint, int*, int>)Com.Method(happened, 35))(happened, &state);
            Com.Release(ref happened);
            Com.Check(state);
            if (kind == wantsPicture) Wants++;
            else if (kind == hasPicture) Take();
        }
    }

    public void Give(nint picture, long time, long lasts)
    {
        nint buffer = 0, sample = 0;
        try
        {
            Com.Check(Film32.MFCreateDXGISurfaceBuffer(Film32.Texture, picture, 0, 0, out buffer));
            // By itself such a buffer says that it is empty, and some encoders believe that.
            uint size;
            Com.Check(((delegate* unmanaged<nint, uint*, int>)Com.Method(buffer, 7))(buffer, &size));
            Com.Check(((delegate* unmanaged<nint, uint, int>)Com.Method(buffer, 6))(buffer, size));
            sample = Film32.Sample(buffer, time, lasts);
            Com.Check(((delegate* unmanaged<nint, uint, nint, uint, int>)Com.Method(_encoder, 24))(_encoder, 0, sample, 0));
            (Wants, InWork) = (Wants - 1, InWork + 1);
        }
        finally
        {
            Com.Release(ref sample);
            Com.Release(ref buffer);
        }
    }

    private void Take()
    {
        var piece = new Film32.OutputPiece();
        uint state;
        var result = ((delegate* unmanaged<nint, uint, uint, Film32.OutputPiece*, uint*, int>)Com.Method(_encoder, 25))(_encoder, 0, 1, &piece, &state);
        Com.Release(ref piece.Events);
        if (result == Film32.HasChanged)
        {
            nint type;
            Com.Check(((delegate* unmanaged<nint, uint, uint, nint*, int>)Com.Method(_encoder, 14))(_encoder, 0, 0, &type));
            var taken = SetOutput(type);
            Com.Release(ref type);
            Com.Check(taken);
            return;
        }
        Com.Check(result);
        InWork--;
        try
        {
            var (isKey, time) = (Film32.Number(piece.Sample, Film32.IsKey) != 0, Film32.TimeOf(piece.Sample));
            Film32.Read(piece.Sample, (data, _) =>
            {
                if (isKey && !HasSetup(data)) _made([.. Setup(), .. data], time, isKey);
                else _made(data, time, isKey);
            });
        }
        finally
        {
            Com.Release(ref piece.Sample);
        }
    }

    private static bool HasSetup(ReadOnlySpan<byte> picture)
    {
        const int sequence = 7;
        for (var i = 0; i + 3 < Math.Min(picture.Length, 200); i++)
            if (picture[i] == 0 && picture[i + 1] == 0 && picture[i + 2] == 1 && (picture[i + 3] & 31) == sequence) return true;
        return false;
    }

    /// <summary>Some encoders say how the film is made only once, beside it. A film that begins later needs that too.</summary>
    private byte[] Setup()
    {
        if (_setup.Length > 0) return _setup;
        nint type;
        Com.Check(((delegate* unmanaged<nint, uint, nint*, int>)Com.Method(_encoder, 18))(_encoder, 0, &type));
        _setup = Film32.Bytes(type, Film32.SequenceHeader);
        Com.Release(ref type);
        return _setup;
    }

    public void Dispose()
    {
        if (_encoder != 0) Film32.Tell(_encoder, End);
        Com.Release(ref _events);
        Com.Release(ref _encoder);
        Com.Release(ref _manager);
    }
}
