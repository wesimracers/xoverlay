namespace Wsr.Engineer.Audio;

/// <param name="Bluetooth">A trap as a microphone: while it is open, a classic Bluetooth headset plays everything, the game too, in telephone quality.</param>
public sealed record AudioDevice(string Id, string Name, bool Default, bool Bluetooth = false);

/// <summary>Gets about 20 ms of sound on an audio thread. The sound is only there during the call.</summary>
public delegate void SoundHandler(ReadOnlySpan<byte> pcm);

public interface IMicrophone
{
    /// <summary>Never waits: Windows is asked in the background, so the first answer is empty. Ask again a moment later.</summary>
    IReadOnlyList<AudioDevice> Devices { get; }

    /// <summary>What is wrong and what to do, for the user. Empty when all is well. Look at it when a recording is over or stays silent.</summary>
    string Problem { get; }

    /// <summary>After dispose returns, <paramref name="onSound"/> is not called again.</summary>
    IDisposable Record(string deviceId, int sampleRate, SoundHandler onSound);
}

/// <summary>Any thread may call it and nobody waits for a driver. <see cref="Heard"/> and <see cref="Stop"/> are fit for the race thread.</summary>
public interface ISpeaker
{
    /// <summary>Never waits: Windows is asked in the background, so the first answer is empty. Ask again a moment later.</summary>
    IReadOnlyList<AudioDevice> Devices { get; }

    /// <summary>What is wrong and what to do, for the user. Empty when all is well.</summary>
    string Problem { get; }

    void Configure(string deviceId, float volume, bool radio);

    /// <summary>
    /// Adds sound (16 bit, mono) to the end of what is playing. Returns where it ends on the clock of <see cref="Heard"/>.
    /// A whole clip starts at once, a stream when 0.2 s of it have arrived.
    /// </summary>
    TimeSpan Play(ReadOnlySpan<byte> pcm, int sampleRate);

    /// <summary>All sound really heard since the app started. Stands still while nothing plays, never starts again at zero.</summary>
    TimeSpan Heard { get; }

    /// <summary>Silence at once; forgets everything not played yet and returns <see cref="Heard"/>.</summary>
    TimeSpan Stop();

    /// <summary>Until everything added so far was heard, stopped, or given up because there is no working speaker.</summary>
    Task WhenSilentAsync(CancellationToken stop);

    /// <summary>The short knock of the talk button: high when it goes down, low when it is let go.</summary>
    void Click(bool down);
}

public interface ILocalVoice : Ai.ITextToSpeech;
