using System.Diagnostics;
using Wsr.App.Native;

namespace Wsr.App.Sound;

/// <param name="time">When its first moment sounded, on the clock of <see cref="SoundTap.Now"/>.</param>
internal delegate void SoundMoment(long time, ReadOnlySpan<short> sound);

internal sealed unsafe partial class CoreAudio
{
    /// <summary>Listens to what the PC plays, or to the microphone: always the device that Windows uses by itself, in two channels.</summary>
    internal static SoundTap OpenTap(bool ofSpeakers, int rate)
    {
        const uint asItPlays = 0x20000;
        return new SoundTap(Open(ofSpeakers ? Playing : Recording, "", rate, channels: 2, TicksPerSecond / 2, out var id, out _, ofSpeakers ? asItPlays : 0), id);
    }

    /// <summary>The device that Windows uses by itself. Empty when there is none.</summary>
    internal static string Usual(bool ofSpeakers)
    {
        var finder = Com.Create(FinderType, Finder);
        try
        {
            return DefaultId(finder, ofSpeakers ? Playing : Recording);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return "";
        }
        finally
        {
            Com.Release(ref finder);
        }
    }

    /// <summary>What a device plays or hears, with the time of every piece.</summary>
    internal sealed class SoundTap : IDisposable
    {
        private static readonly Guid Reader = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
        private nint _client, _reader;

        public SoundTap(nint client, string id)
        {
            (_client, Id) = (client, id);
            try
            {
                _reader = Service(client, Reader);
                Com.Check(((delegate* unmanaged<nint, int>)Com.Method(client, 10))(client));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>Of the device.</summary>
        public string Id { get; }

        /// <summary>In units of 100 nanoseconds, the clock that Windows uses for sound.</summary>
        public static long Now => Stopwatch.GetElapsedTime(0).Ticks;

        /// <summary>All that has come since the last time. Nothing comes while nobody plays anything.</summary>
        /// <exception cref="System.Runtime.InteropServices.ExternalException">The device is gone.</exception>
        public void Read(SoundMoment onSound)
        {
            while (true)
            {
                uint count, flags;
                ulong time;
                short* data;
                Com.Check(((delegate* unmanaged<nint, uint*, int>)Com.Method(_reader, 5))(_reader, &count));
                if (count == 0) return;
                Com.Check(((delegate* unmanaged<nint, short**, uint*, uint*, ulong*, ulong*, int>)Com.Method(_reader, 3))(_reader, &data, &count, &flags, null, &time));
                if (count == 0) return;
                const uint silent = 2, timeIsWrong = 4;
                // A silent piece needs no place: the line is silent where nobody says anything.
                if ((flags & silent) == 0) onSound((flags & timeIsWrong) != 0 ? Now - (count * 10_000_000L / 48000) : (long)time, new ReadOnlySpan<short>(data, (int)count * 2));
                Com.Check(((delegate* unmanaged<nint, uint, int>)Com.Method(_reader, 4))(_reader, count));
            }
        }

        public void Dispose()
        {
            if (_client != 0) ((delegate* unmanaged<nint, int>)Com.Method(_client, 11))(_client);
            Com.Release(ref _reader);
            Com.Release(ref _client);
        }
    }
}
