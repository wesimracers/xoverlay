using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;

namespace Wsr.App.Sound;

/// <summary>The newer voices of Windows 10 and 11 (Windows.Media.SpeechSynthesis). Only Microsoft's own voices appear here.</summary>
internal sealed unsafe partial class WinRtVoices : IVoiceEngine
{
    private const string TypeName = "Windows.Media.SpeechSynthesis.SpeechSynthesizer";
    private static readonly Guid Statics = new("7D526ECC-7533-4C3F-85BE-888C2BAEEBDC"), Synthesizer = new("CE9F7C76-97F4-4CED-AD68-D51C458E45C6"),
        PlainStream = new("0000000C-0000-0000-C000-000000000046");
    private readonly List<nint> _voices = [];
    private readonly List<VoiceInfo> _infos = [];
    private nint _speaker;

    public WinRtVoices()
    {
        nint statics = 0, all = 0;
        try
        {
            statics = WinRt.Statics(TypeName, Statics);
            Com.Check(((delegate* unmanaged<nint, nint*, int>)Com.Method(statics, 6))(statics, &all));
            uint count;
            Com.Check(((delegate* unmanaged<nint, uint*, int>)Com.Method(all, 7))(all, &count));
            for (var i = 0u; i < count; i++)
            {
                nint voice;
                Com.Check(((delegate* unmanaged<nint, uint, nint*, int>)Com.Method(all, 6))(all, i, &voice));
                _voices.Add(voice);
                var name = VoiceChoice.ShortName(WinRt.TextOf(voice, 6));
                _infos.Add(new VoiceInfo(name, name, [WinRt.TextOf(voice, 8)]));
            }
            if (count > 0) _speaker = WinRt.Make(TypeName, Synthesizer);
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
        }
    }

    public IReadOnlyList<VoiceInfo> Voices => _infos;

    public (short[] Sound, int SampleRate) Speak(int voice, string text)
    {
        nint words = 0, operation = 0, result = 0, stream = 0;
        try
        {
            Com.Check(((delegate* unmanaged<nint, nint, int>)Com.Method(_speaker, 8))(_speaker, _voices[voice]));
            words = WinRt.Text(text);
            Com.Check(((delegate* unmanaged<nint, nint, nint*, int>)Com.Method(_speaker, 6))(_speaker, words, &operation));
            // As long as it takes: whoever wants the sentence has a time limit and leaves this thread behind if it passes.
            WinRt.Finish(operation, int.MaxValue, CancellationToken.None);
            Com.Check(((delegate* unmanaged<nint, nint*, int>)Com.Method(operation, 8))(operation, &result));
            Com.Check(CreateStreamOverRandomAccessStream(result, PlainStream, out stream));
            var (pcm, rate) = Wav.Read(ReadAll(stream));
            return (MemoryMarshal.Cast<byte, short>(pcm.Span).ToArray(), rate);
        }
        finally
        {
            Com.Release(ref stream);
            Com.Release(ref result);
            Com.Release(ref operation);
            WinRt.Forget(words);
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

    public void Dispose()
    {
        Com.Release(ref _speaker);
        Com.Release(_voices);
    }

    [LibraryImport("shcore")]
    private static partial int CreateStreamOverRandomAccessStream(nint source, in Guid contract, out nint stream);
}
