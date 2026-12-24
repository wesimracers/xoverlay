using System.Diagnostics;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Drawing;
using Wsr.Core.Review;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>There is only one clipboard: nobody else may use it meanwhile.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class OneClipboard
{
    public const string Name = "one clipboard";
}

/// <summary>What the pages before and after the race need from Windows.</summary>
[Collection(OneClipboard.Name)]
public sealed unsafe class ReviewWindowsTests
{
    [Fact]
    public void A_copied_picture_arrives_in_other_programs_as_it_was()
    {
        const uint bitmap = 2, deviceIndependent = 8, newest = 17, copy = 0x00CC0020;
        using var picture = new Surface(5, 3);
        for (var i = 0; i < 15; i++) picture.Pixels[i] = 0xFF000000 | (uint)((i + 1) * 0x0A0B0C);
        OnWindowThread(() =>
        {
            var window = MainWindow.Current!;
            window.WriteClipboard(picture);
            Assert.True(User32.OpenClipboard(window.Handle));
            try
            {
                Assert.All([deviceIndependent, newest], form => Assert.NotEqual(0, User32.GetClipboardData(form)));
                using var target = new Dib(5, 3);
                var source = Gdi32.CreateCompatibleDC(0);
                var before = Gdi32.SelectObject(source, User32.GetClipboardData(bitmap));
                Assert.True(Gdi32.BitBlt(target.Dc, 0, 0, 5, 3, source, 0, 0, copy));
                Gdi32.SelectObject(source, before);
                Gdi32.DeleteDC(source);
                for (var y = 0; y < 3; y++)
                    for (var x = 0; x < 5; x++) Assert.Equal(picture.Row(y)[x] & 0xFFFFFF, target.Surface.Row(y)[x] & 0xFFFFFF);
            }
            finally
            {
                User32.CloseClipboard();
            }
            Assert.Equal("", window.ReadClipboard());
            window.WriteClipboard("text again");
            Assert.Equal("text again", window.ReadClipboard());
        });
    }

    [Fact]
    public void The_program_that_keeps_the_processor_busy_is_known_by_its_name()
    {
        using var busy = Process.Start(new ProcessStartInfo("cmd.exe", "/d /c for /L %i in (0,0,1) do @rem") { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            var (before, began) = (Programs.Times(), Stopwatch.GetTimestamp());
            Thread.Sleep(1500);
            var (after, passed) = (Programs.Times(), Stopwatch.GetElapsedTime(began));
            Assert.True(after.Count > 10);
            Assert.InRange((after["cmd"] - before.GetValueOrDefault("cmd")).TotalSeconds, 0.4, 10);
            // Whoever else is busy on this machine: when nobody but these two counts, it is this one.
            Dictionary<string, TimeSpan> Only(Dictionary<string, TimeSpan> all) => all.Where(program => program.Key is "cmd" or "explorer").ToDictionary();
            Assert.Equal("cmd", BusyProgram.Between(Only(before), Only(after), passed, []));
        }
        finally
        {
            busy.Kill();
        }
    }

    [Fact]
    public void Windows_says_how_full_the_memory_is() => Assert.InRange(Smoothness.MemoryLoad(), 1, 100);

    [Fact]
    public void The_background_thread_counts_its_work_also_while_a_job_runs()
    {
        using var worker = new Worker();
        using var begun = new ManualResetEventSlim();
        using var end = new ManualResetEventSlim();
        Assert.InRange(worker.Busy.TotalMilliseconds, 0, 1);
        worker.Run(() =>
        {
            begun.Set();
            end.Wait();
        });
        begun.Wait();
        Thread.Sleep(120);
        Assert.InRange(worker.Busy.TotalMilliseconds, 100, 10_000);
        end.Set();
        using var last = new ManualResetEventSlim();
        worker.Run(last.Set);
        last.Wait();
        Thread.Sleep(50);
        var done = worker.Busy;
        Thread.Sleep(50);
        Assert.Equal(done, worker.Busy);
    }

    private static void OnWindowThread(Action test)
    {
        Exception? fault = null;
        var thread = new Thread(() =>
        {
            try
            {
                MainWindow.Open(new Shell([new GeneralPage()]), new StandInApp(), 0);
                test();
            }
            catch (Exception error)
            {
                fault = error;
            }
            finally
            {
                MainWindow.Current?.Dispose();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(fault);
    }
}
