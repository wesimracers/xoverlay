using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using Wsr.App.Games;
using Wsr.App.Native;
using Wsr.Core.Games.IRacing;

namespace Wsr.App.Tests;

/// <summary>What only Windows can show: memory of another program, and messages to it.</summary>
public sealed unsafe class GameAccessTests
{
    private static readonly ConcurrentQueue<(uint Command, int Amount)> Arrived = new();
    private static uint _message;

    [Fact]
    public void Memory_of_a_game_is_read_and_let_go()
    {
        var name = $@"Local\wsr-game-{Environment.ProcessId}";
        using var memory = new SharedMemory(name, name + "-news");
        Assert.False(memory.TryOpen());
        using (var file = MemoryMappedFile.CreateNew(name, 100_000))
        using (new EventWaitHandle(false, EventResetMode.ManualReset, name + "-news"))
        using (var view = file.CreateViewAccessor())
        {
            view.Write(99_000, 1234);
            Assert.True(memory.TryOpen());
            Assert.True(memory.Bytes.Length >= 100_000);
            Assert.Equal(1234, BinaryPrimitives.ReadInt32LittleEndian(memory.Bytes[99_000..]));
            Assert.NotEqual(0, memory.NewsEvent);
            view.Write(99_000, 5678);
            Assert.Equal(5678, BinaryPrimitives.ReadInt32LittleEndian(memory.Bytes[99_000..]));
        }
        // The game has gone, but Windows keeps the memory as long as we hold it.
        Assert.Equal(5678, BinaryPrimitives.ReadInt32LittleEndian(memory.Bytes[99_000..]));
        memory.Close();
        Assert.False(memory.IsOpen || memory.TryOpen());
        Assert.Equal(0, memory.NewsEvent);
    }

    [Fact]
    public void A_message_reaches_the_game_as_two_numbers()
    {
        _message = User32.RegisterWindowMessage(GameMessage.Name);
        var game = new Thread(() =>
        {
            fixed (char* name = "wsr.test.game")
            {
                User32.RegisterClassEx(new WindowClass { Size = (uint)sizeof(WindowClass), Procedure = &Receive, Instance = Kernel32.GetModuleHandle(0), ClassName = name });
            }
            var window = User32.CreateWindowEx(0, "wsr.test.game", "", User32.WS_POPUP, 0, 0, 0, 0, 0, 0, Kernel32.GetModuleHandle(0), 0);
            for (var until = Environment.TickCount64 + 5000; Arrived.Count < 2 && Environment.TickCount64 < until; Thread.Sleep(5))
                while (User32.PeekMessage(out var message, window, 0, 0, User32.PM_REMOVE)) User32.DispatchMessage(message);
            User32.DestroyWindow(window);
        });
        game.Start();
        Thread.Sleep(300);
        GameMail.Send(GameMessage.ForFile(on: true));
        GameMail.Send(GameMessage.ForFile(on: false));
        game.Join();
        Assert.Equal([(0x0001000Au, 0), (0x0000000Au, 0)], Arrived);
    }

    [UnmanagedCallersOnly]
    private static nint Receive(nint window, uint message, nuint w, nint l)
    {
        if (message == _message) Arrived.Enqueue(((uint)w, (int)l));
        return User32.DefWindowProc(window, message, w, l);
    }
}
