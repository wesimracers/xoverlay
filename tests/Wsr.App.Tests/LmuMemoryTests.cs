using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using Wsr.App.Games;

namespace Wsr.App.Tests;

public sealed partial class LmuMemoryTests
{
    [LibraryImport("kernel32")]
    private static partial uint WaitForSingleObject(nint handle, uint milliseconds);

    [Fact]
    public void The_alarm_rings_sixty_times_a_second_for_whoever_waits()
    {
        var name = $"wsr-lmu-{Environment.ProcessId}";
        using var memory = new LmuMemory(name);
        Assert.False(memory.TryOpen());
        Assert.Equal(0, memory.NewsEvent);
        using var shared = MemoryMappedFile.CreateNew(name, 5000);
        using (var view = shared.CreateViewAccessor()) view.Write(4999, (byte)7);
        Assert.True(memory.TryOpen());
        Assert.Equal(7, memory.Bytes[4999]);
        Assert.Equal(0u, WaitForSingleObject(memory.NewsEvent, 500));
        // A busy PC swallows some, but not in every one of three seconds.
        var second = double.MaxValue;
        for (var tries = 0; tries < 3 && second > 1.6; tries++)
        {
            var started = Stopwatch.GetTimestamp();
            for (var i = 0; i < 60; i++) Assert.Equal(0u, WaitForSingleObject(memory.NewsEvent, 500));
            second = Stopwatch.GetElapsedTime(started).TotalSeconds;
        }
        Assert.InRange(second, 0.9, 1.6);
        // Whoever is woken by something else in between, and asks again, does not put it off: once that left 0 to 3 rings.
        var (rings, again) = (0, Stopwatch.GetTimestamp());
        while (Stopwatch.GetElapsedTime(again).TotalSeconds < 0.5)
            if (WaitForSingleObject(memory.NewsEvent, 1) == 0) rings++;
        Assert.InRange(rings, 8, 32);
        memory.Close();
        Assert.True(memory.Bytes.IsEmpty);
    }
}
