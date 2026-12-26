using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Wsr.App.Guard;
using Wsr.App.Input;
using Wsr.App.Native;
using Wsr.Core.Buttons;
using Wsr.Core.Guard;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>On a real desktop, with a program that plays a game and one that plays a rude pop-up. Needs a session with a screen.</summary>
[Collection(Alone.Name)]
public sealed partial class QuietRaceTests : WithFolder
{
    private readonly List<Process> _started = [];

    [Fact]
    public void A_popup_over_the_game_disappears_and_comes_back_after_the_race() => OnWindowThread(() =>
    {
        var game = Copy("WsrFakeGame");
        var popup = Copy("WsrFakePopup");
        uint before = 0, during = 0, after = 0;
        FocusTimeout(ref before);
        using var guard = new QuietRace(action => action(), _folder);
        // guard.Apply(new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0 } });  // 261226-174142 CLA
        guard.Apply(new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0, DoNotDisturb = false } });  // 261226-174142 CLA
        var running = Start(game, $"game 8 \"{popup}\"");
        Pump(() => Foreground() == running.Id, 4);
        Assert.Equal("WsrFakeGame", Process.GetProcessById(Foreground()).ProcessName);
        FocusTimeout(ref during);
        Pump(() => guard.Interruptions.Any(item => item.Program == "WsrFakePopup"), 6);
        var stranger = Assert.Single(guard.Interruptions, item => item.Program == "WsrFakePopup");
        Pump(() => Foreground() == running.Id, 2);
        Assert.Equal(running.Id, Foreground());
        Assert.NotEqual(InterruptionResult.Refused, stranger.Result);
        running.WaitForExit(12000);
        guard.Check();
        Pump(() => Shows("WsrFakePopup"), 3);
        Assert.True(Shows("WsrFakePopup"));
        FocusTimeout(ref after);
        Assert.Equal(before, after);
        Assert.False(File.Exists(Path.Combine(_folder, "quiet.json")));
        Console.WriteLine($"focus timeout before {before}, during {during}, after {after}; {string.Join("; ", guard.Interruptions.Select(item => $"{item.Program} {item.Result} {item.Times}x"))}");
    });

    /// <summary>The part of Windows behind that switch falls over on some machines, also when a person throws it. Then it is left alone, and notifications go out of sight all the same.</summary>
    [Fact]
    public void The_bell_of_Windows_stands_as_before_after_the_race() => OnWindowThread(() =>
    {
        var (before, refused) = (DoNotDisturb.Now(), Path.Combine(_folder, "quiet-refused.txt"));
        using var guard = new QuietRace(action => action(), _folder);
        guard.Apply(new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0 } });
        var running = Start(Copy("WsrFakeGame"), "game 5");
        Pump(() => Foreground() == running.Id, 4);
        Pump(() => false, 1);
        var during = DoNotDisturb.Now();
        Assert.True(during == DoNotDisturb.On || guard.WindowsRefuses || before is null || before != DoNotDisturb.Off, $"{before} {during}");
        Assert.Equal(guard.WindowsRefuses, File.Exists(refused));
        running.WaitForExit(9000);
        for (var tries = 0; tries < 6 && File.Exists(Path.Combine(_folder, "quiet.json")); tries++)
        {
            guard.Check();
            Pump(() => false, 1);
        }
        Assert.False(File.Exists(Path.Combine(_folder, "quiet.json")));
        Console.WriteLine($"bell before {before}, during {during}, after {DoNotDisturb.Now()}, refused {guard.WindowsRefuses}");
        if (!guard.WindowsRefuses) Assert.Equal(before, DoNotDisturb.Now());
    });

    /// <summary>He has left the game for the window of this app. Then nobody disturbs a race, and above all nobody sends him back into it.</summary>
    [Fact]
    public void Whoever_works_in_our_own_window_is_not_sent_back_to_the_game() => OnWindowThread(() =>
    {
        const uint popup = 0x80000000, visible = 0x10000000, takesClicks = 0x100, down = 2, up = 4;
        var game = Copy("WsrFakeGame");
        using var guard = new QuietRace(action => action(), _folder);
        // guard.Apply(new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0 } });  // 261226-174142 CLA
        guard.Apply(new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0, DoNotDisturb = false } });  // 261226-174142 CLA
        var running = Start(game, "game 14");
        Pump(() => Foreground() == running.Id, 4);
        Assert.Equal(running.Id, Foreground());
        var ours = User32.CreateWindowEx(User32.WS_EX_TOPMOST, "STATIC", "wesimracers test", popup | visible | takesClicks, 100, 100, 400, 300, 0, 0, Kernel32.GetModuleHandle(0), 0);
        Assert.NotEqual(0, SetCursorPos(300, 250));
        Mouse(down, 0, 0, 0, 0);
        Mouse(up, 0, 0, 0, 0);
        Pump(() => Foreground() == Environment.ProcessId, 3);
        Assert.Equal(Environment.ProcessId, Foreground());
        Start(Copy("WsrFakePopup"), "popup 30");
        Pump(() => Shows("WsrFakePopup"), 6);
        Pump(() => false, 1.5);
        Assert.NotEqual(running.Id, Foreground());
        Assert.True(Shows("WsrFakePopup"));
        Assert.DoesNotContain(guard.Interruptions, item => item.Program == "WsrFakePopup");
        User32.DestroyWindow(ours);
    });

    [LibraryImport("user32")]
    private static partial int SetCursorPos(int x, int y);

    [LibraryImport("user32", EntryPoint = "mouse_event")]
    private static partial void Mouse(uint what, int x, int y, uint data, nuint extra);

    [Fact]
    public void What_was_hidden_comes_back_after_the_race_also_when_the_app_fell_over_meanwhile() => OnWindowThread(() =>
    {
        var (game, popup, file) = (Copy("WsrFakeGame"), Copy("WsrFakePopup"), Path.Combine(_folder, "quiet.json"));
        // var settings = new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0 } };  // 261226-174142 CLA
        var settings = new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0, DoNotDisturb = false } };  // 261226-174142 CLA
        uint before = 0, after = 0;
        FocusTimeout(ref before);
        Process running;
        byte[] left;
        using (var guard = new QuietRace(action => action(), _folder))
        {
            guard.Apply(settings);
            running = Start(game, $"game 12 \"{popup}\"");
            Pump(() => guard.Interruptions.Any(item => item is { Program: "WsrFakePopup", Result: InterruptionResult.Hidden }), 8);
            left = File.ReadAllBytes(file);
        }
        // This one has put everything back in good order. As it is without that:
        Pump(() => Shows("WsrFakePopup"), 3);
        var hidden = Assert.Single(JsonSerializer.Deserialize(left, QuietJson.Default.QuietChanges)!.Moved!);
        User32.ShowWindowAsync((nint)hidden.Window, 0);
        File.WriteAllBytes(file, left);
        using var next = new QuietRace(action => action(), _folder);
        next.Apply(settings);
        Pump(() => false, 1.5);
        next.Check();
        Assert.False(Shows("WsrFakePopup"));        // he is still racing
        running.WaitForExit(15000);
        Pump(() =>
        {
            next.Check();
            return Shows("WsrFakePopup");
        }, 3);
        Assert.True(Shows("WsrFakePopup"));
        FocusTimeout(ref after);
        Assert.Equal((before, false), (after, File.Exists(file)));
    });

    [Fact]
    public void A_program_that_a_button_starts_stays_in_front_of_the_game() => OnWindowThread(() =>
    {
        var (game, tool) = (Copy("WsrFakeGame"), Copy("WsrFakeTool"));
        using var guard = new QuietRace(action => action(), _folder);
        // guard.Apply(new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0 } });  // 261226-174142 CLA
        guard.Apply(new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0, DoNotDisturb = false } });  // 261226-174142 CLA
        var running = Start(game, "game 8");
        Pump(() => Foreground() == running.Id, 4);
        Launcher.Start(new ButtonAction { Kind = ActionKind.Launch, Path = tool, Arguments = "popup 30" }, problem => Assert.Equal("", problem));
        Pump(() => Shows("WsrFakeTool"), 6);
        Pump(() => false, 1);
        Assert.True(Shows("WsrFakeTool"));
        Assert.DoesNotContain(guard.Interruptions, item => item.Program == "WsrFakeTool");
    });

    [Fact]
    public void A_program_that_comes_late_and_by_way_of_another_one_stays_too() => OnWindowThread(() =>
    {
        // Like Discord: its shortcut starts a small program, and that one the real one, which takes its time.
        var (game, starter, tool) = (Copy("WsrFakeGame"), Copy("WsrFakeStarter"), Copy("WsrFakeTool"));
        using var guard = new QuietRace(action => action(), _folder) { StartingTakes = 2 };
        // guard.Apply(new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0 } });  // 261226-174142 CLA
        guard.Apply(new AppSettings { Shield = new ShieldSettings { Games = ["WsrFakeGame"], OwnActionGrace = 0, DoNotDisturb = false } });  // 261226-174142 CLA
        var running = Start(game, "game 12");
        Pump(() => Foreground() == running.Id, 4);
        Launcher.Start(new ButtonAction { Kind = ActionKind.Launch, Path = starter, Arguments = $"starter \"{tool}\" popup 30 4" }, problem => Assert.Equal("", problem));
        Pump(() => Shows("WsrFakeTool"), 9);
        Pump(() => false, 1);
        Assert.True(Shows("WsrFakeTool"));
        Assert.DoesNotContain(guard.Interruptions, item => item.Program == "WsrFakeTool");
        // Whoever comes later without having been asked for goes away as before.
        Start(Copy("WsrFakePopup"), "popup 30");
        Pump(() => guard.Interruptions.Any(item => item.Program == "WsrFakePopup"), 6);
        Assert.Contains(guard.Interruptions, item => item.Program == "WsrFakePopup");
    });

    private string Copy(string name)
    {
        var source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory.Replace(Path.Combine("tests", "Wsr.App.Tests"), Path.Combine("tools", "Wsr.Strangers"), StringComparison.Ordinal)));
        var target = Path.Combine(source, name + ".exe");
        File.Copy(Path.Combine(source, "Wsr.Strangers.exe"), target, overwrite: true);
        return target;
    }

    private Process Start(string program, string arguments)
    {
        var process = Process.Start(program, arguments);
        _started.Add(process);
        return process;
    }

    /// <summary>It has a window that can be seen. Not asked by title: the tests of the updates open one with the same words at the same time.</summary>
    private static bool Shows(string program) => Process.GetProcessesByName(program).Any(process => process.MainWindowHandle != 0);

    private static int Foreground()
    {
        User32.GetWindowThreadProcessId(User32.GetForegroundWindow(), out var process);
        return (int)process;
    }

    private static unsafe void FocusTimeout(ref uint value)
    {
        fixed (uint* target = &value) User32.SystemParametersInfo(0x2000, 0, (nint)target, 0);
    }

    private static void Pump(Func<bool> until, double seconds)
    {
        for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < seconds && !until(); Thread.Sleep(5))
            while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE)) User32.DispatchMessage(message);
    }

    private static void OnWindowThread(Action test)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception error)
            {
                failed = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failed is not null) throw new InvalidOperationException(failed.Message, failed);
    }

    public override void Dispose()
    {
        foreach (var process in _started.Where(process => !process.HasExited).Concat(((string[])["WsrFakePopup", "WsrFakeTool", "WsrFakeStarter"]).SelectMany(Process.GetProcessesByName)))
        {
            process.Kill();
            process.WaitForExit(3000);
        }
        base.Dispose();
    }
}
