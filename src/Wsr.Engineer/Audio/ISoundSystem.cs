using System.Runtime.InteropServices;

namespace Wsr.Engineer.Audio;

/// <summary>
/// What Windows has to provide for sound. Drivers may take seconds or hang, so only sound threads call this. Every method
/// may throw an <see cref="ExternalException"/> with Windows' own code, see <see cref="SoundFault"/>.
/// </summary>
public interface ISoundSystem
{
    IReadOnlyList<AudioDevice> Speakers();

    IReadOnlyList<AudioDevice> Microphones();

    /// <summary>Id of the speaker Windows uses when nobody asks for a special one.</summary>
    string DefaultSpeaker();

    /// <param name="deviceId">Empty = the Windows default.</param>
    IOpenSpeaker OpenSpeaker(string deviceId);

    IOpenMicrophone OpenMicrophone(string deviceId, int sampleRate);
}

/// <summary>A running speaker, 24 kHz mono. Belongs to the thread that opened it.</summary>
public interface IOpenSpeaker : IDisposable
{
    string Id { get; }

    /// <summary>What goes through the air this way is heard long after Windows says so.</summary>
    bool Bluetooth { get; }

    /// <summary>The user has turned this app down to nothing in the volume mixer of Windows, which remembers that.</summary>
    bool Muted { get; }

    /// <summary>Samples that were written and not fetched by Windows yet.</summary>
    int Waiting { get; }

    /// <summary>The first call starts it.</summary>
    void Write(ReadOnlySpan<short> sound);

    /// <summary>How many of the written samples were heard, and at which time (seconds on the clock of Stopwatch) this was true.</summary>
    (long Samples, double Time) Heard { get; }
}

/// <summary>A running microphone. Belongs to the thread that opened it.</summary>
public interface IOpenMicrophone : IDisposable
{
    /// <summary>Hands over everything recorded since the last call, in pieces of any length.</summary>
    void Read(SoundHandler onSound);
}

/// <summary>What Windows says when it refuses something. It decides what the user is told.</summary>
public static class SoundFault
{
    public const int NotFound = unchecked((int)0x80070490), PulledOut = unchecked((int)0x88890004), Denied = unchecked((int)0x80070005), InUse = unchecked((int)0x8889000A),
        NoService = unchecked((int)0x88890010), Stalled = unchecked((int)0x800705B4);
}
