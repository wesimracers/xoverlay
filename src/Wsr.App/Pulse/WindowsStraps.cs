using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Pulse;

namespace Wsr.App.Pulse;

/// <summary>
/// Heart rate straps through the Bluetooth of Windows (Windows.Devices.Bluetooth). No pairing, no driver, no rights are
/// needed. Every call has a thread of its own that asks, waits and cleans up, so nothing in here can hold up anybody else.
/// </summary>
internal sealed class WindowsStraps : IStrapRadio
{
    private const string Name = "Windows.Devices.Bluetooth.", Watcher = Name + "Advertisement.BluetoothLEAdvertisementWatcher", Received = Name + "Advertisement.BluetoothLEAdvertisementReceivedEventArgs",
        Characteristic = Name + "GenericAttributeProfile.GattCharacteristic", Changed = Name + "GenericAttributeProfile.GattValueChangedEventArgs";
    private static readonly Guid AdapterStatics = new("8B02FB6A-AC4C-4741-8661-8EAB7D17EA9F"), WatcherFace = new("A6AC336F-F3D3-4297-8D6C-C81EA6623F40"), ReceivedFace = new("27987DDF-E596-41BE-8D43-9E6731D4A913"),
        ReceivedFace2 = new("12D9C87B-0399-5F0E-A348-53B02B6B162E"), DeviceStatics2 = new("5F12C06B-3BAC-43E8-AD16-563271BD41C2"), DeviceFace3 = new("AEE9E493-44AC-40DC-AF33-B2C13C01CA46"),
        ServiceFace3 = new("B293A950-0C53-437C-A9B3-5C3210C6E569"), CharacteristicFace = new("59CB50C1-5934-4F68-A198-EB864FA44E6B"), ChangedFace = new("D21BDB54-06E3-4ED8-A263-ACFAC8BA7313"),
        BufferBytes = new("905A0FEF-BC53-11DF-8C49-001E4FC686DA");
    /// <summary>Since the Windows 10 of May 2020.</summary>
    private static readonly bool TellsKindOfAddress = Environment.OSVersion.Version.Build >= 19041;
    /// <summary>Bluetooth's own numbers in the form that Windows wants: the service "heart rate" and its "heart rate measurement".</summary>
    private static readonly Guid HeartRate = new("0000180D-0000-1000-8000-00805F9B34FB"), Measurement = new("00002A37-0000-1000-8000-00805F9B34FB");
    internal static readonly Guid ReceivedHandler = WinRt.HandlerFor(Watcher, WatcherFace, Received, ReceivedFace), ChangedHandler = WinRt.HandlerFor(Characteristic, CharacteristicFace, Changed, ChangedFace);
    private const int LookEvery = 1000, LostAfter = 3000, Uncached = 1, CleanUpWithin = 3000;

    /// <summary>Devices of all kinds that the last search has heard. With none at all something else is wrong than the strap.</summary>
    public int Devices { get; private set; }

    public Task<BluetoothState> StateAsync(CancellationToken stop) => OnItsOwn("asking for Bluetooth", () => State(stop), stop);

    public Task SearchAsync(bool thorough, Action<Strap, int> seen, CancellationToken stop) => OnItsOwn("searching", () => Search(thorough, seen, count => Devices = count, stop), stop);

    public Task ListenAsync(Strap strap, Action connected, Action<byte[]> heard, CancellationToken stop) => OnItsOwn("connecting", () => Listen(strap, connected, heard, stop), stop);

    /// <summary>After a stop the thread gets a moment to put everything back. When Windows does not answer, it is left behind.</summary>
    private static async Task<T> OnItsOwn<T>(string step, Func<T> work, CancellationToken stop)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                done.TrySetResult(work());
            }
            catch (OperationCanceledException)
            {
                done.TrySetCanceled(stop);
            }
            catch (ExternalException error)
            {
                done.TrySetException(new StrapException(step, error.ErrorCode));
            }
            catch (Exception error)
            {
                done.TrySetException(error);
            }
        }) { IsBackground = true, Name = "strap" }.Start();
        await using var late = stop.Register(() => _ = GiveUpAsync());
        return await done.Task.ConfigureAwait(false);

        async Task GiveUpAsync()
        {
            await Task.Delay(CleanUpWithin, CancellationToken.None).ConfigureAwait(false);
            done.TrySetCanceled(stop);
        }
    }

    private static BluetoothState State(CancellationToken stop)
    {
        const int off = 2, disabled = 3, noSuchClass = unchecked((int)0x80040154), notMade = unchecked((int)0x80004001);
        nint statics = 0, adapter = 0, radio = 0;
        try
        {
            statics = WinRt.Statics(Name + "BluetoothAdapter", AdapterStatics);
            adapter = Ask(statics, 8, 5000, stop);
            if (adapter == 0 || WinRt.Get<byte>(adapter, 9) == 0) return BluetoothState.Missing;
            radio = Ask(adapter, 13, 5000, stop);
            return radio != 0 && WinRt.Get<int>(radio, 9) is off or disabled ? BluetoothState.Off : BluetoothState.On;
        }
        catch (ExternalException error) when (error.ErrorCode is noSuchClass or notMade)
        {
            // A Windows without the part for Bluetooth.
            return BluetoothState.Missing;
        }
        finally
        {
            Com.Release(ref radio);
            Com.Release(ref adapter);
            Com.Release(ref statics);
        }
    }

    // ---- search ----

    /// <summary>What devices around have told about themselves. Name and service often come in two different messages.</summary>
    private sealed class Around
    {
        private const int Most = 1000;
        private readonly Dictionary<ulong, (string Name, bool HasPulse)> _known = [];

        public int Count
        {
            get
            {
                lock (_known) return _known.Count;
            }
        }

        /// <summary>The name, or null when nothing says that this one has a pulse.</summary>
        public string? Hear(ulong address, string name, bool hasPulse)
        {
            lock (_known)
            {
                if (_known.Count > Most) _known.Clear();
                var before = _known.GetValueOrDefault(address, ("", false));
                var (known, has) = _known[address] = (name.Length > 0 ? name : before.Item1, hasPulse || before.Item2);
                return has ? known : null;
            }
        }
    }

    private static unsafe bool Search(bool thorough, Action<Strap, int> seen, Action<int> counted, CancellationToken stop)
    {
        const int aborted = 4, stopped = 3;
        nint watcher = 0;
        long token = 0;
        var around = new Around();
        using var handler = new WinRtHandler(ReceivedHandler, (_, message) => Hear(message, around, seen));
        try
        {
            watcher = WinRt.Make(Watcher, WatcherFace);
            Com.Check(((delegate* unmanaged<nint, int, int>)Com.Method(watcher, 12))(watcher, thorough ? 1 : 0));
            Com.Check(((delegate* unmanaged<nint, nint, long*, int>)Com.Method(watcher, 19))(watcher, handler.Pointer, &token));
            Com.Check(((delegate* unmanaged<nint, int>)Com.Method(watcher, 17))(watcher));
            while (!stop.WaitHandle.WaitOne(LookEvery))
                if (WinRt.Get<int>(watcher, 10) is aborted or stopped) throw new StrapException("searching, stopped by Windows", 0);
            throw new OperationCanceledException(stop);
        }
        finally
        {
            if (token != 0) _ = ((delegate* unmanaged<nint, long, int>)Com.Method(watcher, 20))(watcher, token);
            if (watcher != 0) _ = ((delegate* unmanaged<nint, int>)Com.Method(watcher, 18))(watcher);
            Com.Release(ref watcher);
            counted(around.Count);
        }
    }

    /// <summary>One message of one device. There may be a hundred a second, so it only looks at what is needed.</summary>
    private static unsafe void Hear(nint message, Around around, Action<Strap, int> seen)
    {
        nint what = 0, services = 0, more = 0;
        try
        {
            what = WinRt.Get<nint>(message, 10);
            services = WinRt.Get<nint>(what, 10);
            var hasPulse = false;
            for (var i = WinRt.Get<uint>(services, 7); i > 0 && !hasPulse;)
            {
                Guid service;
                Com.Check(((delegate* unmanaged<nint, uint, Guid*, int>)Com.Method(services, 6))(services, --i, &service));
                hasPulse = service == HeartRate;
            }
            var address = WinRt.Get<ulong>(message, 7);
            if (around.Hear(address, WinRt.TextOf(what, 8).Trim(), hasPulse) is not { } name) return;
            if (TellsKindOfAddress) more = Com.Query(message, ReceivedFace2);
            seen(new Strap(address, more != 0 && WinRt.Get<int>(more, 6) == 1, name), WinRt.Get<short>(message, 6));
        }
        finally
        {
            Com.Release(ref more);
            Com.Release(ref services);
            Com.Release(ref what);
        }
    }

    // ---- the line ----

    private static unsafe bool Listen(Strap strap, Action connected, Action<byte[]> heard, CancellationToken stop)
    {
        const int notify = 1;
        nint statics = 0, device = 0, service = 0, pulse = 0, operation = 0;
        long token = 0;
        var step = "finding the strap";
        using var handler = new WinRtHandler(ChangedHandler, (_, message) => heard(BytesOf(message)));
        try
        {
            statics = WinRt.Statics(Name + "BluetoothLEDevice", DeviceStatics2);
            Com.Check(((delegate* unmanaged<nint, ulong, int, nint*, int>)Com.Method(statics, 12))(statics, strap.Address, strap.IsRandom ? 1 : 0, &operation));
            device = ResultOf(ref operation, 10_000, stop);
            if (device == 0) throw new StrapException("finding the strap, nobody there", 0);

            step = "asking for its pulse";
            service = First(device, DeviceFace3, 11, HeartRate, step, stop);
            step = "asking for the measurement";
            pulse = First(service, ServiceFace3, 14, Measurement, step, stop);

            step = "switching the messages on";
            Com.Check(((delegate* unmanaged<nint, nint, long*, int>)Com.Method(pulse, 20))(pulse, handler.Pointer, &token));
            Com.Check(((delegate* unmanaged<nint, int, nint*, int>)Com.Method(pulse, 19))(pulse, notify, &operation));
            WinRt.Finish(operation, 10_000, stop);
            Check(WinRt.Get<int>(operation, 8), step);
            connected();
            // Windows mends a short break by itself.
            for (var seen = Environment.TickCount64; Environment.TickCount64 - seen < LostAfter;)
            {
                if (WinRt.Get<int>(device, 9) != 0) seen = Environment.TickCount64;
                if (stop.WaitHandle.WaitOne(LookEvery)) throw new OperationCanceledException(stop);
            }
            return true;
        }
        catch (ExternalException error)
        {
            throw new StrapException(step, error.ErrorCode);
        }
        finally
        {
            if (token != 0) _ = ((delegate* unmanaged<nint, long, int>)Com.Method(pulse, 21))(pulse, token);
            Com.Release(ref operation);
            Com.Release(ref pulse);
            // The strap is free for others only when both have been closed.
            WinRt.Close(ref service);
            WinRt.Close(ref device);
            Com.Release(ref statics);
        }
    }

    /// <summary>The first service or characteristic with this number. Asked from the strap itself and not from what Windows remembers: that is what opens the line.</summary>
    private static unsafe nint First(nint owner, in Guid face, int method, Guid wanted, string step, CancellationToken stop)
    {
        nint asked = 0, operation = 0, result = 0, list = 0;
        try
        {
            asked = Com.Query(owner, face);
            Com.Check(((delegate* unmanaged<nint, Guid, int, nint*, int>)Com.Method(asked, method))(asked, wanted, Uncached, &operation));
            result = ResultOf(ref operation, 20_000, stop);
            Check(WinRt.Get<int>(result, 6), step);
            list = WinRt.Get<nint>(result, 8);
            if (WinRt.Get<uint>(list, 7) == 0) throw new StrapException($"{step}, it has none", 0);
            nint first;
            Com.Check(((delegate* unmanaged<nint, uint, nint*, int>)Com.Method(list, 6))(list, 0, &first));
            return first;
        }
        finally
        {
            Com.Release(ref list);
            Com.Release(ref result);
            Com.Release(ref operation);
            Com.Release(ref asked);
        }
    }

    /// <summary>1 = it does not answer, 2 = it says no, 3 = Windows says no.</summary>
    private static void Check(int answer, string step)
    {
        if (answer != 0) throw new StrapException($"{step}, answer", answer);
    }

    private static unsafe byte[] BytesOf(nint message)
    {
        const int most = 64;
        nint buffer = 0, bytes = 0;
        try
        {
            buffer = WinRt.Get<nint>(message, 6);
            bytes = Com.Query(buffer, BufferBytes);
            byte* start;
            Com.Check(((delegate* unmanaged<nint, byte**, int>)Com.Method(bytes, 3))(bytes, &start));
            return new ReadOnlySpan<byte>(start, (int)Math.Min(WinRt.Get<uint>(buffer, 7), most)).ToArray();
        }
        finally
        {
            Com.Release(ref bytes);
            Com.Release(ref buffer);
        }
    }

    // ---- operations ----

    /// <summary>Starts an operation that needs nothing and waits for the object that it brings, 0 = there is none.</summary>
    private static nint Ask(nint instance, int method, int milliseconds, CancellationToken stop)
    {
        var operation = WinRt.Get<nint>(instance, method);
        return ResultOf(ref operation, milliseconds, stop);
    }

    private static nint ResultOf(ref nint operation, int milliseconds, CancellationToken stop)
    {
        try
        {
            WinRt.Finish(operation, milliseconds, stop);
            return WinRt.Get<nint>(operation, 8);
        }
        finally
        {
            Com.Release(ref operation);
        }
    }
}
