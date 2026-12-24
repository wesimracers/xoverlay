using System.Globalization;
using System.Runtime.InteropServices;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;

namespace Wsr.App.Sound;

/// <summary>The older voices of Windows (SAPI 5). Voices bought from other companies appear only here.</summary>
internal sealed unsafe partial class SapiVoices : IVoiceEngine
{
    private const int SampleRate = Mixer.Rate;
    private static readonly Guid SpeakerType = new("96749377-3391-11D2-9EE3-00C04F797396"), Speaker = new("6C44DF74-72B9-4992-A1EC-EF996E0422D4"),
        StreamType = new("715D9C59-4442-11D2-9605-00C04F8EE628"), Stream = new("12E3CCA9-7518-44C5-A5E7-BA5A79CB929E"),
        CategoryType = new("A910187F-0C7A-45AC-92CC-59EDAFB77B53"), Category = new("2D3D3845-39AF-4850-BBF9-40B49780011D"), WaveFormatId = new("C31ADBAE-527F-4FF5-A230-F62BB61FF70C");
    private readonly List<nint> _voices = [];
    private readonly List<VoiceInfo> _infos = [];
    private nint _speaker;

    public SapiVoices()
    {
        nint category = 0, all = 0;
        try
        {
            category = Com.Create(CategoryType, Category);
            fixed (char* place = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices") Com.Check(((delegate* unmanaged<nint, char*, int, int>)Com.Method(category, 15))(category, place, 0));
            Com.Check(((delegate* unmanaged<nint, char*, char*, nint*, int>)Com.Method(category, 18))(category, null, null, &all));
            nint voice;
            while (((delegate* unmanaged<nint, uint, nint*, uint*, int>)Com.Method(all, 3))(all, 1, &voice, null) == 0)
            {
                _voices.Add(voice);
                _infos.Add(Describe(voice));
                if (_infos[^1].Languages.Count > 0) continue;
                // Nobody can choose a voice that does not say what it speaks.
                _infos.RemoveAt(_infos.Count - 1);
                _voices.RemoveAt(_voices.Count - 1);
                Com.Release(ref voice);
            }
            if (_voices.Count > 0) _speaker = Com.Create(SpeakerType, Speaker);
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            Com.Release(ref all);
            Com.Release(ref category);
        }
    }

    public IReadOnlyList<VoiceInfo> Voices => _infos;

    public (short[] Sound, int SampleRate) Speak(int voice, string text)
    {
        nint memory = 0, stream = 0;
        try
        {
            memory = SHCreateMemStream(null, 0);
            stream = Com.Create(StreamType, Stream);
            var format = new WaveFormat(SampleRate, channels: 1);
            fixed (Guid* kind = &WaveFormatId) Com.Check(((delegate* unmanaged<nint, nint, Guid*, WaveFormat*, int>)Com.Method(stream, 15))(stream, memory, kind, &format));
            Com.Check(((delegate* unmanaged<nint, nint, int>)Com.Method(_speaker, 18))(_speaker, _voices[voice]));
            Com.Check(((delegate* unmanaged<nint, nint, int, int>)Com.Method(_speaker, 13))(_speaker, stream, 0));
            const uint plainText = 0x10;
            fixed (char* words = text) Com.Check(((delegate* unmanaged<nint, char*, uint, uint*, int>)Com.Method(_speaker, 20))(_speaker, words, plainText, null));
            return (Content(memory), SampleRate);
        }
        finally
        {
            Com.Release(ref stream);
            Com.Release(ref memory);
        }
    }

    private static VoiceInfo Describe(nint voice)
    {
        var name = VoiceChoice.ShortName(Value(voice, null));
        nint details;
        fixed (char* key = "Attributes")
            if (((delegate* unmanaged<nint, char*, nint*, int>)Com.Method(voice, 9))(voice, key, &details) < 0) return new VoiceInfo(name, name, [], Feminine: false);
        var info = new VoiceInfo(name, name, [.. Value(details, "Language").Split(';').Select(Tag).Where(tag => tag.Length > 0)], Value(details, "Gender") == "Female");
        Com.Release(ref details);
        return info;
    }

    private static string Value(nint key, string? name)
    {
        char* text;
        fixed (char* letters = name)
            return ((delegate* unmanaged<nint, char*, char**, int>)Com.Method(key, 6))(key, letters, &text) >= 0 ? Com.TakeText(text) : "";
    }

    /// <summary>SAPI writes "416" for Brazilian Portuguese; everybody else says "pt-BR".</summary>
    private static string Tag(string number)
    {
        const int longest = 85;
        var name = stackalloc char[longest];
        return uint.TryParse(number, NumberStyles.HexNumber, null, out var language) && LCIDToLocaleName(language, name, longest, 0) > 0 ? new string(name) : "";
    }

    private static short[] Content(nint memory)
    {
        const uint start = 0, end = 2;
        ulong length;
        Com.Check(Seek(memory, end, &length));
        Com.Check(Seek(memory, start, null));
        var sound = new short[length / 2];
        uint read;
        fixed (short* target = sound) Com.Check(((delegate* unmanaged<nint, void*, uint, uint*, int>)Com.Method(memory, 3))(memory, target, (uint)sound.Length * 2, &read));
        return sound;
    }

    private static int Seek(nint memory, uint from, ulong* place) => ((delegate* unmanaged<nint, long, uint, ulong*, int>)Com.Method(memory, 5))(memory, 0, from, place);

    public void Dispose()
    {
        Com.Release(ref _speaker);
        Com.Release(_voices);
    }

    [LibraryImport("shlwapi")]
    private static partial nint SHCreateMemStream(byte* content, uint length);

    [LibraryImport("kernel32")]
    private static partial int LCIDToLocaleName(uint language, char* name, int room, uint flags);
}
