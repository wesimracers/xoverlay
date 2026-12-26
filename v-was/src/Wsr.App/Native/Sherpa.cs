using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Wsr.Engineer.Ears;

namespace Wsr.App.Native;

/// <summary>
/// The recogniser of the former ears: sherpa-onnx through its C interface, as much of it as we need. The places of the numbers in its structures belong to
/// version 2.0.4 and to no other. Only in the helper: when something is wrong with a file, the library ends its whole program.
/// </summary>
internal sealed unsafe partial class Sherpa : IRecogniser
{
    /// <summary>What we do not set stays zero, and the library takes its usual value.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 640)]
    private struct Wishes
    {
        [FieldOffset(0)] public int SampleRate;
        [FieldOffset(4)] public int Features;
        [FieldOffset(8)] public byte* Encoder;
        [FieldOffset(16)] public byte* Decoder;
        [FieldOffset(24)] public byte* Joiner;
        [FieldOffset(104)] public byte* Tokens;
        [FieldOffset(112)] public int Threads;
        [FieldOffset(128)] public byte* Kind;
    }

    [StructLayout(LayoutKind.Explicit, Size = 128)]
    private struct Answer
    {
        [FieldOffset(0)] public byte* Text;
        [FieldOffset(16)] public int Pieces;
        /// <summary>For every piece of a word the logarithm of how likely it is.</summary>
        [FieldOffset(80)] public float* Likely;
    }

    private const uint FromWindows = 0x800;
    private readonly nint _recogniser;
    private readonly delegate* unmanaged<nint, nint> _open;
    private readonly delegate* unmanaged<nint, int, float*, int, void> _give;
    private readonly delegate* unmanaged<nint, nint, void> _decode;
    private readonly delegate* unmanaged<nint, Answer*> _read;
    private readonly delegate* unmanaged<Answer*, void> _forget;
    private readonly delegate* unmanaged<nint, void> _close;

    /// <param name="folder">Of the files, which nobody can change any more. It must be the present folder too: the library cannot open every name of a folder that Windows allows.</param>
    /// <exception cref="Win32Exception">Windows does not load the libraries.</exception>
    public Sherpa(string folder, int threads)
    {
        // The second one finds the first by its name, because that is there already. Everything else both of them need comes from Windows' own folder,
        // also later: the present one belongs to the files, and others may be able to write into it.
        SetDefaultDllDirectories(FromWindows);
        Load(Path.Combine(folder, EarsParts.Runtime));
        var engine = Load(Path.Combine(folder, EarsParts.Engine));
        nint Find(string name) => NativeLibrary.GetExport(engine, "SherpaOnnx" + name);
        _open = (delegate* unmanaged<nint, nint>)Find("CreateOfflineStream");
        _give = (delegate* unmanaged<nint, int, float*, int, void>)Find("AcceptWaveformOffline");
        _decode = (delegate* unmanaged<nint, nint, void>)Find("DecodeOfflineStream");
        _read = (delegate* unmanaged<nint, Answer*>)Find("GetOfflineStreamResult");
        _forget = (delegate* unmanaged<Answer*, void>)Find("DestroyOfflineRecognizerResult");
        _close = (delegate* unmanaged<nint, void>)Find("DestroyOfflineStream");
        // The compiler puts a zero behind each of these texts.
        fixed (byte* encoder = "encoder.int8.onnx"u8, decoder = "decoder.int8.onnx"u8, joiner = "joiner.int8.onnx"u8, tokens = "tokens.txt"u8, kind = "nemo_transducer"u8)
        {
            var wishes = new Wishes { SampleRate = LocalEars.Rate, Features = 80, Encoder = encoder, Decoder = decoder, Joiner = joiner, Tokens = tokens, Threads = threads, Kind = kind };
            _recogniser = ((delegate* unmanaged<Wishes*, nint>)Find("CreateOfflineRecognizer"))(&wishes);
        }
        if (_recogniser == 0) throw new InvalidOperationException("The recogniser does not take its files.");
    }

    /// <summary>It finds the language by itself, and never says what else it may have been.</summary>
    public (string Text, float[] Likely, string Other) Hear(ReadOnlySpan<float> sound, string language)
    {
        var stream = _open(_recogniser);
        fixed (float* samples = sound) _give(stream, LocalEars.Rate, samples, sound.Length);
        _decode(_recogniser, stream);
        var answer = _read(stream);
        var text = Encoding.UTF8.GetString(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(answer->Text));
        var likely = new float[answer->Likely == null ? 0 : answer->Pieces];
        for (var i = 0; i < likely.Length; i++) likely[i] = MathF.Exp(answer->Likely[i]);
        _forget(answer);
        _close(stream);
        return (text, likely, "");
    }

    private static nint Load(string library)
    {
        var loaded = LoadLibraryEx(library, 0, FromWindows);
        return loaded != 0 ? loaded : throw new Win32Exception();
    }

    [LibraryImport("kernel32", EntryPoint = "LoadLibraryExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint LoadLibraryEx(string file, nint reserved, uint flags);

    [LibraryImport("kernel32")]
    private static partial int SetDefaultDllDirectories(uint flags);
}
