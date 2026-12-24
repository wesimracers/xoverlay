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
        var name = $"wsr-test-{Environment.ProcessId}";
        using var memory = new LmuMemory(name);
        Assert.False(memory.TryOpen());
        Assert.Equal(0, memory.NewsEvent);
        using var shared = MemoryMappedFile.CreateNew(name, 5000);
        using (var view = shared.CreateViewAccessor()) view.Write(4999, (byte)7);
        Assert.True(memory.TryOpen());
        Assert.Equal(7, memory.Bytes[4999]);
        Assert.Equal(0u, WaitForSingleObject(memory.NewsEvent, 500));
        var started = Stopwatch.GetTimestamp();
        for (var i = 0; i < 60; i++) Assert.Equal(0u, WaitForSingleObject(memory.NewsEvent, 500));
        Assert.InRange(Stopwatch.GetElapsedTime(started).TotalSeconds, 0.9, 1.6);
        // Whoever asks often, because something else has woken him, does not put it off.
        for (var i = 0; i < 1000; i++) Assert.NotEqual(0, memory.NewsEvent);
        Assert.Equal(0u, WaitForSingleObject(memory.NewsEvent, 100));
        memory.Close();
        Assert.True(memory.Bytes.IsEmpty);
    }
}
