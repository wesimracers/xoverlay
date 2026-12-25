using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using Wsr.Core.Demo;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Tests;

namespace Wsr.Pretender;

/// <summary>iRacing's memory, its event for every new row, and its ears for pit settings.</summary>
internal sealed unsafe partial class PretendIRacing : IPretendGame
{
    private const int TextStart = 112, TextRoom = 524_288, RowEntries = 48, RowEntry = 16;
    private readonly FakeIRacing _game;
    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private readonly EventWaitHandle _news = new(false, EventResetMode.ManualReset, IRacingReader.EventName);
    private readonly TextWriter _log;
    private readonly int _event;
    private readonly uint _message = RegisterWindowMessage(GameMessage.Name);
    private readonly byte* _shown;
    /// <summary>The crew has done everything, and he is not on the track again.</summary>
    private bool _isServed = true;

    /// <param name="number">The race as iRacing counts them. Another number is another race.</param>
    public PretendIRacing(RaceSimulator race, Frame frame, TextWriter log, int number) : this(race.CarCount, log)
    {
        (_event, _game.LapMetres) = (number, race.Info.Track.LengthMetres);
        WriteText(race, frame);
    }

    /// <summary>It plays a replay that somebody has saved.</summary>
    public PretendIRacing(FakeIRacingReplay replay, TextWriter log) : this(0, log) => Load(replay);

    private PretendIRacing(int cars, TextWriter log)
    {
        const int paceCars = 8;
        (_log, _game) = (log, new FakeIRacing(Math.Max(64, cars) + paceCars));
        _file = MemoryMappedFile.CreateOrOpen(IRacingReader.MemoryName, _game.Block.Length);
        _view = _file.CreateViewAccessor();
        _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _shown);
        _game.Block.CopyTo(new Span<byte>(_shown, _game.Block.Length));
    }

    /// <summary>What was open is closed: the game says that nothing runs.</summary>
    public void Close() => Connect(false);

    /// <summary>Another file is there.</summary>
    public void Load(FakeIRacingReplay replay)
    {
        _game.LapMetres = replay.LapMetres;
        replay.WriteText(_game);
        HandOutText();
        Connect(true);
    }

    private void Connect(bool isThere)
    {
        _game.Connected = isThere;
        Copy(4, 4);
    }

    public void Show(FakeIRacingReplay replay)
    {
        replay.Show(_game);
        _game.Publish();
        HandOut();
    }

    public void Show(RaceSimulator race, Frame frame, int row)
    {
        lock (_game)
        {
            Order(frame);
            _game.Take(frame);
            _game.Publish();
        }
        if (row % 60 == 0) WriteText(race, frame);
        HandOut();
    }

    /// <summary>In the order of the game: the row is announced, written, confirmed, and only then the newest.</summary>
    private void HandOut()
    {
        var block = _game.Block.AsSpan();
        var entry = RowEntries + (block[44] * RowEntry);
        var start = BinaryPrimitives.ReadInt32LittleEndian(block[(entry + 4)..]);
        Copy(entry + 8, 4);
        Thread.MemoryBarrier();
        Copy(start, _game.Row.Length);
        Thread.MemoryBarrier();
        Copy(entry, 4);
        Copy(40, 8);
        PulseEvent(_news.SafeWaitHandle.DangerousGetHandle());
    }

    /// <summary>A full tank for every stop. Like the real game it takes that off the list when the crew is done, and asks for it again on the track.</summary>
    private void Order(Frame frame)
    {
        var player = frame.Player;
        var isServed = player is { InPitStall: true, PitServiceActive: false } || (_isServed && frame.HasPlayer && frame.PlayerCar.OnPitRoad);
        if (isServed) _game.PitServices = 0;
        else if (_isServed) (_game.PitServices, _game.PitFuel) = ((uint)PitService.Fuel, MathF.Round(player.FuelLitres / player.FuelFraction));
        _isServed = isServed;
    }

    public void Receive(uint message, uint command, int amount)
    {
        if (message != _message) return;
        lock (_game) _game.Receive(new GameMessage(command, amount));
        _log.WriteLine($"received 0x{command:X8} {amount}");
    }

    private void WriteText(RaceSimulator race, Frame frame)
    {
        _game.WriteText(FakeIRacing.Describe(race.Info, frame, frame.PlayerIndex, _event));
        HandOutText();
    }

    /// <summary>The text first, its number afterwards.</summary>
    private void HandOutText()
    {
        Copy(TextStart, TextRoom);
        Thread.MemoryBarrier();
        Copy(12, 4);
    }

    private void Copy(int start, int length) => _game.Block.AsSpan(start, length).CopyTo(new Span<byte>(_shown + start, length));

    public void Dispose()
    {
        _view.SafeMemoryMappedViewHandle.ReleasePointer();
        _view.Dispose();
        _file.Dispose();
        _news.Dispose();
    }

    [LibraryImport("kernel32")]
    private static partial int PulseEvent(nint handle);

    [LibraryImport("user32", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);
}
