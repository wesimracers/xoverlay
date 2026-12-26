using System.Collections.Concurrent;
using System.Threading.Channels;
using Wsr.Core.Pulse;

namespace Wsr.Tests;

/// <summary>Bluetooth without an antenna: a test decides what is switched on, who is in reach, and what a strap says.</summary>
internal sealed class FakeStrapRadio : IStrapRadio
{
    private readonly Lock _order = new();
    private readonly List<(Strap Strap, int Signal)> _inReach = [];
    private TaskCompletionSource _news = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Channel<byte[]?>? _line;

    public BluetoothState State { get; set; } = BluetoothState.On;
    /// <summary>What was asked for, in order: "state", "search", "thorough search", "listen".</summary>
    public ConcurrentQueue<string> Asked { get; } = new();
    /// <summary>Addresses that somebody has tried to connect to.</summary>
    public ConcurrentQueue<ulong> Tried { get; } = new();
    /// <summary>Set: connecting ends with this number of Windows.</summary>
    public int Fault { get; set; }
    /// <summary>Connecting never ends by itself, as with a device that has just gone away.</summary>
    public bool Hangs { get; set; }
    public int Searches => Asked.Count(what => what.EndsWith("search", StringComparison.Ordinal));
    public bool IsConnected => _line is not null;

    /// <summary>From now on it shows itself, or with another signal.</summary>
    public void Shows(Strap strap, int signal = -60)
    {
        lock (_order)
        {
            _inReach.RemoveAll(other => other.Strap.Address == strap.Address);
            _inReach.Add((strap, signal));
            var news = _news;
            _news = new(TaskCreationOptions.RunContinuationsAsynchronously);
            news.SetResult();
        }
    }

    public void GoesAway(Strap strap)
    {
        lock (_order) _inReach.RemoveAll(other => other.Strap.Address == strap.Address);
        Loses();
    }

    /// <summary>The line breaks, and the strap may still be there.</summary>
    public void Loses() => _line?.Writer.TryWrite(null);

    public void Says(params byte[] message) => _line!.Writer.TryWrite(message);

    public Task<BluetoothState> StateAsync(CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        Asked.Enqueue("state");
        return Task.FromResult(State);
    }

    public async Task SearchAsync(bool thorough, Action<Strap, int> seen, CancellationToken stop)
    {
        Asked.Enqueue(thorough ? "thorough search" : "search");
        while (true)
        {
            Task news;
            (Strap, int)[] now;
            lock (_order) (news, now) = (_news.Task, [.. _inReach]);
            foreach (var (strap, signal) in now) seen(strap, signal);
            await news.WaitAsync(stop);
        }
    }

    public async Task ListenAsync(Strap strap, Action connected, Action<byte[]> heard, CancellationToken stop)
    {
        Asked.Enqueue("listen");
        Tried.Enqueue(strap.Address);
        if (Hangs) await Task.Delay(Timeout.Infinite, stop);
        bool isThere;
        lock (_order) isThere = _inReach.Exists(other => other.Strap.Address == strap.Address);
        if (Fault != 0 || !isThere) throw new StrapException("connecting", Fault);
        var line = Channel.CreateUnbounded<byte[]?>();
        _line = line;
        try
        {
            connected();
            while (await line.Reader.ReadAsync(stop) is { } message) heard(message);
        }
        finally
        {
            _line = null;
        }
    }
}
