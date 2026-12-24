namespace Wsr.Engineer.Audio;

public sealed record AudioDevice(string Id, string Name, bool Default);

/// <summary>Gets about 20 ms of sound on an audio thread. The sound is only there during the call.</summary>
public delegate void SoundHandler(ReadOnlySpan<byte> pcm);

public interface IMicrophone
{
    IReadOnlyList<AudioDevice> Devices { get; }

    /// <summary>After dispose returns, <paramref name="onSound"/> is not called again.</summary>
    IDisposable Record(string deviceId, int sampleRate, SoundHandler onSound);
}

public interface ISpeaker
{
    IReadOnlyList<AudioDevice> Devices { get; }

    void Configure(string deviceId, float volume, bool radio);

    /// <summary>Adds sound to the end of what is playing. Returns where it ends on the clock of <see cref="Heard"/>.</summary>
    TimeSpan Play(ReadOnlySpan<byte> pcm, int sampleRate);

    /// <summary>All sound really heard since the app started. Stands still while nothing plays, never starts again at zero.</summary>
    TimeSpan Heard { get; }

    /// <summary>Silence at once; forgets everything not played yet and returns <see cref="Heard"/>.</summary>
    TimeSpan Stop();

    Task WhenSilentAsync(CancellationToken stop);

    void Click(bool down);
}

public interface ILocalVoice : Ai.ITextToSpeech;
