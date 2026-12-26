using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Engineer.Audio;

namespace Wsr.App.Sound;

/// <summary>
/// Windows' own sound interface (WASAPI) in its friendly form: always shared with the game, and never the "communications"
/// device, because Windows would then turn the game down. Windows converts between our format and that of the device.
/// </summary>
internal sealed unsafe partial class CoreAudio : ISoundSystem
{
    private const int Playing = 0, Recording = 1, TicksPerSecond = 10_000_000;
    private static readonly Guid FinderType = new("BCDE0395-E52F-467C-8E3D-C4579291692E"), Finder = new("A95664D2-9614-4F35-A746-DE8DB63617E6"),
        Client = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), DeviceProperties = new("A45C254E-DF1C-4EFD-8020-67D146A850E0");

    public IReadOnlyList<AudioDevice> Speakers() => Devices(Playing);

    public IReadOnlyList<AudioDevice> Microphones() => Devices(Recording);

    public string DefaultSpeaker()
    {
        var finder = Com.Create(FinderType, Finder);
        try
        {
            return DefaultId(finder, Playing);
        }
        finally
        {
            Com.Release(ref finder);
        }
    }

    public IOpenSpeaker OpenSpeaker(string deviceId)
    {
        // Two channels: on a surround system one channel alone would come from the middle speaker, which many people do not have.
        var client = Open(Playing, deviceId, Mixer.Rate, channels: 2, TicksPerSecond / 5, out var id, out var bluetooth);
        return new OpenSpeakerStream(client, id, bluetooth);
    }

    public IOpenMicrophone OpenMicrophone(string deviceId, int sampleRate) => new OpenMicrophoneStream(Open(Recording, deviceId, sampleRate, channels: 1, TicksPerSecond / 2, out _, out _));

    // private static nint Open(int direction, string deviceId, int sampleRate, ushort channels, long bufferTicks, out string id, out bool bluetooth)  // 261226-110601 CLA
    private static nint Open(int direction, string deviceId, int sampleRate, ushort channels, long bufferTicks, out string id, out bool bluetooth, uint more = 0)  // 261226-110601 CLA
    {
        nint finder = 0, device = 0, client = 0;
        try
        {
            finder = Com.Create(FinderType, Finder);
            device = Find(finder, direction, deviceId);
            (id, bluetooth) = (IdOf(device), IsBluetooth(device));
            const uint anywhere = 23, convertFormat = 0x80000000, convertWell = 0x08000000;
            fixed (Guid* contract = &Client) Com.Check(((delegate* unmanaged<nint, Guid*, uint, nint, nint*, int>)Com.Method(device, 3))(device, contract, anywhere, 0, &client));
            var format = new WaveFormat(sampleRate, channels);
            // Com.Check(((delegate* unmanaged<nint, int, uint, long, long, WaveFormat*, Guid*, int>)Com.Method(client, 3))(client, 0, convertFormat | convertWell, bufferTicks, 0, &format, null));  // 261226-110601 CLA
            Com.Check(((delegate* unmanaged<nint, int, uint, long, long, WaveFormat*, Guid*, int>)Com.Method(client, 3))(client, 0, convertFormat | convertWell | more, bufferTicks, 0, &format, null));  // 261226-110601 CLA
            return client;
        }
        catch
        {
            Com.Release(ref client);
            throw;
        }
        finally
        {
            Com.Release(ref device);
            Com.Release(ref finder);
        }
    }

    private static nint Find(nint finder, int direction, string deviceId)
    {
        nint device;
        if (deviceId.Length == 0)
        {
            const int console = 0;
            Com.Check(((delegate* unmanaged<nint, int, int, nint*, int>)Com.Method(finder, 4))(finder, direction, console, &device));
            return device;
        }
        fixed (char* id = deviceId) Com.Check(((delegate* unmanaged<nint, char*, nint*, int>)Com.Method(finder, 5))(finder, id, &device));
        uint state;
        var result = ((delegate* unmanaged<nint, uint*, int>)Com.Method(device, 6))(device, &state);
        const uint active = 1;
        if (result >= 0 && state == active) return device;
        Com.Release(ref device);
        throw new ExternalException("The device is not there.", SoundFault.NotFound);
    }

    private static string DefaultId(nint finder, int direction)
    {
        var device = Find(finder, direction, "");
        try
        {
            return IdOf(device);
        }
        finally
        {
            Com.Release(ref device);
        }
    }

    private static List<AudioDevice> Devices(int direction)
    {
        var list = new List<AudioDevice>();
        nint finder = 0, all = 0, device = 0;
        try
        {
            finder = Com.Create(FinderType, Finder);
            const uint active = 1;
            Com.Check(((delegate* unmanaged<nint, int, uint, nint*, int>)Com.Method(finder, 3))(finder, direction, active, &all));
            uint count;
            Com.Check(((delegate* unmanaged<nint, uint*, int>)Com.Method(all, 3))(all, &count));
            var usual = count > 0 ? DefaultId(finder, direction) : "";
            for (var i = 0u; i < count; i++)
            {
                Com.Check(((delegate* unmanaged<nint, uint, nint*, int>)Com.Method(all, 4))(all, i, &device));
                var id = IdOf(device);
                list.Add(new AudioDevice(id, Property(device, 14), id == usual, IsBluetooth(device)));
                Com.Release(ref device);
            }
            return list;
        }
        finally
        {
            Com.Release(ref device);
            Com.Release(ref all);
            Com.Release(ref finder);
        }
    }

    private static string IdOf(nint device)
    {
        char* id;
        Com.Check(((delegate* unmanaged<nint, char**, int>)Com.Method(device, 5))(device, &id));
        return Com.TakeText(id);
    }

    private static bool IsBluetooth(nint device) => Property(device, 24).StartsWith("BTH", StringComparison.Ordinal);

    /// <summary>14 = the name as the sound settings of Windows show it, 24 = how it is connected ("USB", "HDAUDIO", "BTHENUM", ...).</summary>
    private static string Property(nint device, uint number)
    {
        nint store;
        if (((delegate* unmanaged<nint, uint, nint*, int>)Com.Method(device, 4))(device, 0, &store) < 0) return "";
        var key = new PropertyKey { Group = DeviceProperties, Number = number };
        PropertyValue value = default;
        try
        {
            const ushort text = 31;
            var result = ((delegate* unmanaged<nint, PropertyKey*, PropertyValue*, int>)Com.Method(store, 5))(store, &key, &value);
            return result >= 0 && value.Type == text ? new string((char*)value.Data) : "";
        }
        finally
        {
            PropVariantClear(&value);
            Com.Release(ref store);
        }
    }

    private static nint Service(nint client, in Guid contract)
    {
        nint service;
        fixed (Guid* id = &contract) Com.Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Com.Method(client, 14))(client, id, &service));
        return service;
    }

    [LibraryImport("ole32")]
    private static partial int PropVariantClear(PropertyValue* value);

    [LibraryImport("avrt", EntryPoint = "AvSetMmThreadCharacteristicsW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint JoinTask(string task, ref uint index);

    [LibraryImport("avrt", EntryPoint = "AvRevertMmThreadCharacteristics")]
    private static partial int LeaveTask(nint task);

    private struct PropertyKey { public Guid Group; public uint Number; }

    private struct PropertyValue { public ushort Type, Reserved0, Reserved1, Reserved2; public nint Data, More; }

    private sealed class OpenSpeakerStream : IOpenSpeaker
    {
        private static readonly Guid Writer = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), Clock = new("CD63314F-3FBA-4A1B-812C-EF96358728E7"),
            Session = new("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), Session2 = new("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), Volume = new("87CE5498-68D6-44E5-9215-6DA47EF883D8");
        private readonly nint _task;
        private readonly double _clockSpeed;
        private nint _client, _writer, _clock;
        private long _written;

        public OpenSpeakerStream(nint client, string id, bool bluetooth)
        {
            (_client, Id, Bluetooth) = (client, id, bluetooth);
            try
            {
                _writer = Service(client, Writer);
                _clock = Service(client, Clock);
                ulong speed;
                Com.Check(((delegate* unmanaged<nint, ulong*, int>)Com.Method(_clock, 3))(_clock, &speed));
                _clockSpeed = Math.Max(1, speed);
                try
                {
                    StayLoudInCalls();
                    Muted = IsMuted();
                }
                catch (ExternalException)
                {
                    // He can be heard without both.
                }
                // The processor belongs to the game, but a gap in a sentence is worse than the few microseconds this thread needs.
                var index = 0u;
                _task = JoinTask("Audio", ref index);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public string Id { get; }
        public bool Bluetooth { get; }
        public bool Muted { get; }

        public int Waiting
        {
            get
            {
                uint count;
                Com.Check(((delegate* unmanaged<nint, uint*, int>)Com.Method(_client, 6))(_client, &count));
                return (int)count;
            }
        }

        public (long Samples, double Time) Heard
        {
            get
            {
                ulong place, ticks;
                Com.Check(((delegate* unmanaged<nint, ulong*, ulong*, int>)Com.Method(_clock, 4))(_clock, &place, &ticks));
                // Some drivers have a broken clock. Nothing is heard before Windows fetched it, and at most half a second later.
                var fetched = _written - Waiting;
                return (Math.Clamp((long)(place / _clockSpeed * Mixer.Rate), fetched - (Mixer.Rate / 2), fetched), ticks / (double)TicksPerSecond);
            }
        }

        public void Write(ReadOnlySpan<short> sound)
        {
            if (sound.IsEmpty) return;
            short* target;
            Com.Check(((delegate* unmanaged<nint, uint, short**, int>)Com.Method(_writer, 3))(_writer, (uint)sound.Length, &target));
            for (var i = 0; i < sound.Length; i++) target[i * 2] = target[(i * 2) + 1] = sound[i];
            Com.Check(((delegate* unmanaged<nint, uint, uint, int>)Com.Method(_writer, 4))(_writer, (uint)sound.Length, 0));
            if (_written == 0) Com.Check(((delegate* unmanaged<nint, int>)Com.Method(_client, 10))(_client));
            _written += sound.Length;
        }

        /// <summary>When a call begins in Discord or Teams, Windows turns all other programs down. The engineer stays as loud as he was.</summary>
        private void StayLoudInCalls()
        {
            nint session = 0, more = 0;
            try
            {
                session = Service(_client, Session);
                more = Com.Query(session, Session2);
                Com.Check(((delegate* unmanaged<nint, int, int>)Com.Method(more, 16))(more, 1));
            }
            finally
            {
                Com.Release(ref more);
                Com.Release(ref session);
            }
        }

        private bool IsMuted()
        {
            var volume = Service(_client, Volume);
            var (level, muted) = (1f, 0);
            _ = ((delegate* unmanaged<nint, float*, int>)Com.Method(volume, 4))(volume, &level);
            _ = ((delegate* unmanaged<nint, int*, int>)Com.Method(volume, 6))(volume, &muted);
            Com.Release(ref volume);
            return muted != 0 || level < 0.01f;
        }

        public void Dispose()
        {
            if (_written > 0) ((delegate* unmanaged<nint, int>)Com.Method(_client, 11))(_client);
            Com.Release(ref _clock);
            Com.Release(ref _writer);
            Com.Release(ref _client);
            if (_task != 0) LeaveTask(_task);
        }
    }

    private sealed class OpenMicrophoneStream : IOpenMicrophone
    {
        private static readonly Guid Reader = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
        private nint _client, _reader;

        public OpenMicrophoneStream(nint client)
        {
            _client = client;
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

        public void Read(SoundHandler onSound)
        {
            while (true)
            {
                uint count, flags;
                byte* data;
                Com.Check(((delegate* unmanaged<nint, uint*, int>)Com.Method(_reader, 5))(_reader, &count));
                if (count == 0) return;
                Com.Check(((delegate* unmanaged<nint, byte**, uint*, uint*, ulong*, ulong*, int>)Com.Method(_reader, 3))(_reader, &data, &count, &flags, null, null));
                if (count == 0) return;
                const uint silent = 2;
                onSound((flags & silent) != 0 ? new byte[count * 2] : new ReadOnlySpan<byte>(data, (int)count * 2));
                Com.Check(((delegate* unmanaged<nint, uint, int>)Com.Method(_reader, 4))(_reader, count));
            }
        }

        public void Dispose()
        {
            ((delegate* unmanaged<nint, int>)Com.Method(_client, 11))(_client);
            Com.Release(ref _reader);
            Com.Release(ref _client);
        }
    }
}

/// <summary>Plain 16 bit sound, as both sound interfaces of Windows want it described.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal readonly struct WaveFormat(int sampleRate, ushort channels)
{
    private readonly ushort _kind = 1, _channels = channels;
    private readonly int _sampleRate = sampleRate, _bytesPerSecond = sampleRate * channels * 2;
    private readonly ushort _bytesPerStep = (ushort)(channels * 2), _bits = 16, _more = 0;
}
