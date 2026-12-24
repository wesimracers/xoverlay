using System.Runtime.InteropServices;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;

namespace Wsr.App.Sound;

/// <summary>The newer voices of Windows 10 and 11 (Windows.Media.SpeechSynthesis). Only Microsoft's own voices appear here.</summary>
internal sealed unsafe partial class WinRtVoices : IVoiceEngine
{
    private const string TypeName = "Windows.Media.SpeechSynthesis.SpeechSynthesizer";
    private static readonly Guid Statics = new("7D526ECC-7533-4C3F-85BE-888C2BAEEBDC"), Synthesizer = new("CE9F7C76-97F4-4CED-AD68-D51C458E45C6"), Operation = new("00000036-0000-0000-C000-000000000046"),
        PlainStream = new("0000000C-0000-0000-C000-000000000046");
    private readonly List<nint> _voices = [];
    private readonly List<VoiceInfo> _infos = [];
    private nint _speaker;

    public WinRtVoices()
    {
        nint type = 0, statics = 0, all = 0;
        try
        {
            type = Text(TypeName);
            Com.Check(RoGetActivationFactory(type, Statics, out statics));
            Com.Check(((delegate* unmanaged<nint, nint*, int>)Com.Method(statics, 6))(statics, &all));
            uint count;
            Com.Check(((delegate* unmanaged<nint, uint*, int>)Com.Method(all, 7))(all, &count));
            for (var i = 0u; i < count; i++)
            {
                nint voice;
                Com.Check(((delegate* unmanaged<nint, uint, nint*, int>)Com.Method(all, 6))(all, i, &voice));
                _voices.Add(voice);
                int gender;
                Com.Check(((delegate* unmanaged<nint, int*, int>)Com.Method(voice, 10))(voice, &gender));
                var name = VoiceChoice.ShortName(Property(voice, 6));
                _infos.Add(new VoiceInfo(name, name, [Property(voice, 8)], Feminine: gender == 1));
            }
            if (count == 0) return;
            Com.Check(RoActivateInstance(type, out var made));
            try
            {
                _speaker = Com.Query(made, Synthesizer);
            }
            finally
            {
                Com.Release(ref made);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            Com.Release(ref all);
            Com.Release(ref statics);
            _ = WindowsDeleteString(type);
        }
    }

    public IReadOnlyList<VoiceInfo> Voices => _infos;

    public (short[] Sound, int SampleRate) Speak(int voice, string text)
    {
        nint words = 0, operation = 0, progress = 0, result = 0, stream = 0;
        try
        {
            Com.Check(((delegate* unmanaged<nint, nint, int>)Com.Method(_speaker, 8))(_speaker, _voices[voice]));
            words = Text(text);
            Com.Check(((delegate* unmanaged<nint, nint, nint*, int>)Com.Method(_speaker, 6))(_speaker, words, &operation));
            progress = Com.Query(operation, Operation);
            Finish(progress);
            Com.Check(((delegate* unmanaged<nint, nint*, int>)Com.Method(operation, 8))(operation, &result));
            Com.Check(CreateStreamOverRandomAccessStream(result, PlainStream, out stream));
            var (pcm, rate) = Wav.Read(ReadAll(stream));
            return (MemoryMarshal.Cast<byte, short>(pcm.Span).ToArray(), rate);
        }
        finally
        {
            Com.Release(ref stream);
            Com.Release(ref result);
            Com.Release(ref progress);
            Com.Release(ref operation);
            _ = WindowsDeleteString(words);
        }
    }

    /// <summary>Waits as long as it takes: whoever wants the sentence has a time limit and leaves this thread behind if it passes.</summary>
    private static void Finish(nint progress)
    {
        const int running = 0, completed = 1;
        while (true)
        {
            int state;
            Com.Check(((delegate* unmanaged<nint, int*, int>)Com.Method(progress, 7))(progress, &state));
            if (state == completed) return;
            if (state != running)
            {
                int error;
                Com.Check(((delegate* unmanaged<nint, int*, int>)Com.Method(progress, 8))(progress, &error));
                Com.Check(error);
                throw new SoundException(error);
            }
            Thread.Sleep(5);
        }
    }

    private static byte[] ReadAll(nint stream)
    {
        var all = new List<byte>();
        var piece = stackalloc byte[16384];
        while (true)
        {
            uint count;
            Com.Check(((delegate* unmanaged<nint, byte*, uint, uint*, int>)Com.Method(stream, 3))(stream, piece, 16384, &count));
            if (count == 0) return [.. all];
            all.AddRange(new ReadOnlySpan<byte>(piece, (int)count));
        }
    }

    private static string Property(nint voice, int number)
    {
        nint text;
        Com.Check(((delegate* unmanaged<nint, nint*, int>)Com.Method(voice, number))(voice, &text));
        uint length;
        var value = new string(WindowsGetStringRawBuffer(text, &length), 0, (int)length);
        _ = WindowsDeleteString(text);
        return value;
    }

    private static nint Text(string value)
    {
        nint made;
        fixed (char* letters = value) Com.Check(WindowsCreateString(letters, (uint)value.Length, &made));
        return made;
    }

    public void Dispose()
    {
        Com.Release(ref _speaker);
        Com.Release(_voices);
    }

    [LibraryImport("combase")]
    private static partial int WindowsCreateString(char* text, uint length, nint* made);

    [LibraryImport("combase")]
    private static partial int WindowsDeleteString(nint text);

    [LibraryImport("combase")]
    private static partial char* WindowsGetStringRawBuffer(nint text, uint* length);

    [LibraryImport("combase")]
    private static partial int RoGetActivationFactory(nint type, in Guid contract, out nint factory);

    [LibraryImport("combase")]
    private static partial int RoActivateInstance(nint type, out nint made);

    [LibraryImport("shcore")]
    private static partial int CreateStreamOverRandomAccessStream(nint source, in Guid contract, out nint stream);
}
