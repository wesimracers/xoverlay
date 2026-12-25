using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Wsr.Engineer.Ears;

namespace Wsr.App.Native;

/// <summary>
/// The model of the better ears, run by ONNX Runtime through its C interface, as much of it as we need. Its functions stand in a table, each at a place that never changes:
/// new ones only come behind them. Only in the helper: a wrong file must not take the app with it.
/// </summary>
internal sealed unsafe partial class Onnx : IHearingModel
{
    /// <summary>Of the interface that this table was read from. Every later library still has it.</summary>
    private const uint Version = 17;
    /// <summary>Places in the table, with the names that they have in onnxruntime_c_api.h.</summary>
    private const int GetErrorMessage = 2, CreateEnv = 3, DisableTelemetryEvents = 6, CreateSession = 7, RunSession = 9, CreateSessionOptions = 10, DisableCpuMemArena = 19, SetIntraOpNumThreads = 24, SetInterOpNumThreads = 25,
        CreateTensorWithData = 49, GetTensorMutableData = 51, GetTensorShapeElementCount = 64, GetTensorTypeAndShape = 65, CreateCpuMemoryInfo = 69, ReleaseStatus = 93, ReleaseValue = 96, ReleaseTensorTypeAndShapeInfo = 99, ReleaseSessionOptions = 100, AddSessionConfigEntry = 130;
    /// <summary>Kinds of numbers in a tensor.</summary>
    private const int Floats = 1, Longs = 7;
    /// <summary>What the writing half remembers: eight layers of 512 numbers for each piece.</summary>
    private const int Layers = 8, Width = 512;
    private const uint FromWindows = 0x800;
    private static readonly string[] Hears = ["audio_signal", "length"], Heard = ["encoder_embeddings", "encoder_mask"], Reads = ["input_ids", .. Heard, "decoder_mems"], Writes = ["logits", "decoder_hidden_states"];
    private readonly void** _table;
    private readonly nint _environment, _memory, _listens, _writes;
    /// <summary>What was heard, in the words of the model, and what it has written so far.</summary>
    private readonly nint[] _heard = new nint[2];
    private nint _written, _values;

    /// <param name="folder">Of the files, which nobody can change any more.</param>
    /// <exception cref="Win32Exception">Windows does not load the library.</exception>
    /// <exception cref="InvalidOperationException">It does not take the model.</exception>
    public Onnx(string folder, int threads)
    {
        // Everything else that it needs comes from Windows' own folder, also later.
        SetDefaultDllDirectories(FromWindows);
        var library = LoadLibraryEx(Path.Combine(folder, EarsParts.Runtime), 0, FromWindows);
        if (library == 0) throw new Win32Exception();
        var begin = ((delegate* unmanaged<void**>)NativeLibrary.GetExport(library, "OrtGetApiBase"))();
        _table = ((delegate* unmanaged<uint, void**>)begin[0])(Version);
        fixed (byte* name = "ears"u8) Check(((delegate* unmanaged<int, byte*, out nint, nint>)_table[CreateEnv])(3, name, out _environment));
        // It would tell Microsoft which models run here.
        Check(((delegate* unmanaged<nint, nint>)_table[DisableTelemetryEvents])(_environment));
        Check(((delegate* unmanaged<int, int, out nint, nint>)_table[CreateCpuMemoryInfo])(0, 0, out _memory));
        Check(((delegate* unmanaged<out nint, nint>)_table[CreateSessionOptions])(out var options));
        Check(((delegate* unmanaged<nint, int, nint>)_table[SetIntraOpNumThreads])(options, threads));
        Check(((delegate* unmanaged<nint, int, nint>)_table[SetInterOpNumThreads])(options, 1));
        // Else it keeps all the memory that its longest sound has needed.
        Check(((delegate* unmanaged<nint, nint>)_table[DisableCpuMemArena])(options));
        // Its threads would go on running for a while after every answer, in case that another question comes. Beside a game they have to stop.
        fixed (byte* key = "session.intra_op.allow_spinning"u8, no = "0"u8) Check(((delegate* unmanaged<nint, byte*, byte*, nint>)_table[AddSessionConfigEntry])(options, key, no));
        _listens = Open(Path.Combine(folder, EarsParts.Listens), options);
        _writes = Open(Path.Combine(folder, EarsParts.Writes), options);
        ((delegate* unmanaged<nint, void>)_table[ReleaseSessionOptions])(options);
    }

    public void Listen(ReadOnlySpan<float> picture, int steps)
    {
        Forget(ref _heard[0]);
        Forget(ref _heard[1]);
        long length = steps;
        fixed (float* values = picture)
        {
            nint[] sound = [Tensor(values, picture.Length * sizeof(float), Floats, [1, picture.Length / steps, steps]), Tensor(&length, sizeof(long), Longs, [1])];
            Run(_listens, Hears, sound, Heard, _heard);
            foreach (var value in sound) Release(value);
        }
    }

    public ReadOnlySpan<float> Write(ReadOnlySpan<long> pieces, bool afresh)
    {
        if (afresh) Forget(ref _written);
        Forget(ref _values);
        var nothing = 0f;
        if (_written == 0) _written = Tensor(&nothing, 0, Floats, [Layers, 1, 0, Width]);
        var next = new nint[2];
        fixed (long* numbers = pieces)
        {
            var asked = Tensor(numbers, pieces.Length * sizeof(long), Longs, [1, pieces.Length]);
            Run(_writes, Reads, [asked, .. _heard, _written], Writes, next);
            Release(asked);
        }
        Forget(ref _written);
        (_values, _written) = (next[0], next[1]);
        Check(((delegate* unmanaged<nint, out float*, nint>)_table[GetTensorMutableData])(_values, out var values));
        Check(((delegate* unmanaged<nint, out nint, nint>)_table[GetTensorTypeAndShape])(_values, out var shape));
        Check(((delegate* unmanaged<nint, out nint, nint>)_table[GetTensorShapeElementCount])(shape, out var count));
        ((delegate* unmanaged<nint, void>)_table[ReleaseTensorTypeAndShapeInfo])(shape);
        return new ReadOnlySpan<float>(values, (int)count);
    }

    private nint Open(string file, nint options)
    {
        fixed (char* path = file)
        {
            Check(((delegate* unmanaged<nint, char*, nint, out nint, nint>)_table[CreateSession])(_environment, path, options, out var session));
            return session;
        }
    }

    /// <summary>Numbers in a form that the library takes. They stay where they are, so they must not move before it is released.</summary>
    private nint Tensor(void* numbers, int bytes, int kind, ReadOnlySpan<long> shape)
    {
        fixed (long* sizes = shape)
        {
            Check(((delegate* unmanaged<nint, void*, nint, long*, nint, int, out nint, nint>)_table[CreateTensorWithData])(_memory, numbers, bytes, sizes, shape.Length, kind, out var value));
            return value;
        }
    }

    private void Run(nint session, string[] inputs, nint[] values, string[] outputs, nint[] results)
    {
        var names = inputs.Concat(outputs).Select(name => Marshal.StringToCoTaskMemUTF8(name)).ToArray();
        try
        {
            fixed (nint* name = names, value = values, result = results)
                Check(((delegate* unmanaged<nint, nint, nint*, nint*, nint, nint*, nint, nint*, nint>)_table[RunSession])(session, 0, name, value, inputs.Length, name + inputs.Length, outputs.Length, result));
        }
        finally
        {
            foreach (var name in names) Marshal.FreeCoTaskMem(name);
        }
    }

    private void Release(nint value) => ((delegate* unmanaged<nint, void>)_table[ReleaseValue])(value);

    private void Forget(ref nint value)
    {
        if (value != 0) Release(value);
        value = 0;
    }

    /// <param name="status">Zero = all is well.</param>
    private void Check(nint status)
    {
        if (status == 0) return;
        var message = Encoding.UTF8.GetString(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(((delegate* unmanaged<nint, byte*>)_table[GetErrorMessage])(status)));
        ((delegate* unmanaged<nint, void>)_table[ReleaseStatus])(status);
        throw new InvalidOperationException(message);
    }

    [LibraryImport("kernel32", EntryPoint = "LoadLibraryExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint LoadLibraryEx(string file, nint reserved, uint flags);

    [LibraryImport("kernel32")]
    private static partial int SetDefaultDllDirectories(uint flags);
}
