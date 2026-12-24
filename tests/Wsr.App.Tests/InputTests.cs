using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.App.Input;
using Wsr.App.Native;
using Wsr.Core.Buttons;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Tests;

/// <summary>There is only one keyboard, and a window of another test in front would change what keys do. So these tests run alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class OneKeyboard
{
    public const string Name = "keyboard";
}

/// <summary>Real keys on a real Windows. Uses keys that no keyboard has, and two numbers that are no keys at all, so nothing else on the PC reacts.</summary>
[Collection(OneKeyboard.Name)]
public sealed unsafe partial class InputTests
{
    private const string NoKeyName = "VK0xE8", NoOtherKeyName = "VK0x97";
    private const int F13 = 0x7C, F14 = 0x7D, F15 = 0x7E, NoKey = 0xE8, NoOtherKey = 0x97, Ctrl = 0xA2, Alt = 0xA4;
    private static readonly Dictionary<string, Sim> NoGames = [];

    /// <summary>Like another program or a hand: without our mark.</summary>
    private static void Send(int key, bool down)
    {
        var input = new SentInput { Type = 1, Key = (ushort)key, KeyFlags = down ? 0u : 2u };
        Assert.Equal(1u, InputApi.SendInput(1, &input, sizeof(SentInput)));
    }

    private static bool IsDown(int key) => User32.GetAsyncKeyState(key) < 0;

    private static void WaitFor(Func<bool> condition, string what, int milliseconds = 3000)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.ElapsedMilliseconds < milliseconds, $"waited in vain for: {what}");
            while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE)) User32.DispatchMessage(message);
            Thread.Sleep(1);
        }
    }

    private sealed class Host : IInputHost
    {
        public readonly List<string> Said = [];
        public int Changes;
        public string All { get { lock (Said) return string.Join(", ", Said); } }
        public void Do(AppCommand command) { lock (Said) Said.Add(command + (command.Released ? " ends" : "")); }
        public void Changed() => Interlocked.Increment(ref Changes);
        public void ProfileChosen(string name) { lock (Said) Said.Add($"profile {name}"); }
        public void Learned(string id, FoundDevice device) { }
        public void Say(string problem) { lock (Said) Said.Add(problem); }
    }

    private static Mapping Line(string input, ActionKind kind, string value, bool block = true) =>
        new() { Input = input, Block = block, Action = new ButtonAction { Kind = kind, Keys = value, Command = value, Profile = value } };

    private static ButtonSettings Settings(params Mapping[] lines) => new() { Always = [], Profiles = [new ButtonProfile { Mappings = [.. lines] }] };

    [Fact]
    public void Structures_have_the_size_that_Windows_expects()
    {
        Assert.Equal((40, 48, 24, 32, 16), (sizeof(SentInput), sizeof(RawEvent), sizeof(KeyHit), sizeof(MouseHit), sizeof(RawDevice)));
        Assert.Equal((12, 64, 72, 72, 32, 32), (sizeof(HidAttributes), sizeof(HidCaps), sizeof(HidButtons), sizeof(HidValue), sizeof(PendingRead), sizeof(DeviceNotice)));
    }

    [Fact]
    public void A_blocked_key_does_something_else_and_nobody_sees_it()
    {
        var host = new Host();
        using var loop = new InputLoop(host, NoGames, Settings(Line("Key:F13", ActionKind.App, "talk"), Line("Key:F14", ActionKind.SendKeys, NoKeyName), Line("Key:F15", ActionKind.App, "mark", block: false)), Situation.None);
        WaitFor(() => loop.State is { Now.Profile: "Default" }, "the profile");
        Thread.Sleep(200);
        Send(F13, true);
        WaitFor(() => host.All == "talk", "talk");
        Assert.False(IsDown(F13));
        Send(F13, false);
        WaitFor(() => host.All == "talk, talk ends", "the end of talk");
        Send(F14, true);
        WaitFor(() => IsDown(NoKey), "our key down");
        Send(F14, false);
        WaitFor(() => !IsDown(NoKey), "our key up");
        Send(F15, true);
        WaitFor(() => host.All.EndsWith("mark", StringComparison.Ordinal), "mark");
        Assert.True(IsDown(F15));
        Send(F15, false);
    }

    [Fact]
    public void Nothing_stays_down_when_the_thread_ends()
    {
        var loop = new InputLoop(new Host(), NoGames, Settings(Line("Key:F14", ActionKind.SendKeys, NoKeyName)), Situation.None);
        WaitFor(() => loop.State is { Now.Profile: "Default" }, "the profile");
        Thread.Sleep(200);
        Send(F14, true);
        WaitFor(() => IsDown(NoKey), "our key down");
        loop.Dispose();
        Assert.False(IsDown(NoKey));
        Send(F14, false);
    }

    /// <summary>As after a crash, or after somebody has ended the app in the task manager while a button was held.</summary>
    [Fact]
    public void What_an_app_that_fell_over_has_held_down_goes_up_with_the_next_start()
    {
        Send(NoKey, true);
        Send(NoOtherKey, true);
        WaitFor(() => IsDown(NoKey) && IsDown(NoOtherKey), "both keys down");
        var settings = Settings(Line("Key:F14", ActionKind.SendKeys, NoKeyName));
        using (var loop = new InputLoop(new Host(), NoGames, settings, Situation.None))
        {
            WaitFor(() => loop.State is not null, "the first look");
            Assert.True(IsDown(NoKey));     // after a good end nobody touches what is held
        }
        using (var loop = new InputLoop(new Host(), NoGames, settings, Situation.None, fellOver: true)) WaitFor(() => !IsDown(NoKey), "the key that this app presses up");
        Assert.True(IsDown(NoOtherKey));    // that is somebody else's
        Send(NoOtherKey, false);
    }

    /// <summary>The whole PC waits for this answer with every key.</summary>
    [Fact]
    public void The_hook_answers_in_well_under_a_millisecond()
    {
        var news = InputApi.CreateEvent(0, 0, 0, 0);
        using var hooks = new HookThread(news);
        var answers = new byte[256 * 16];
        Array.Fill(answers, (byte)(ButtonPlan.Tell | ButtonPlan.Block), F13 * 16, 16);
        hooks.Use(answers, null);
        Thread.Sleep(300);
        Assert.False(hooks.Failed);
        const int keys = 400;
        var (times, told) = (new double[keys], 0);
        for (var i = 0; i < keys; i++)
        {
            var start = Stopwatch.GetTimestamp();
            Send(F13, i % 2 == 0);
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            while (hooks.TryRead(out var happened, out _))
            {
                Assert.Equal((InputId.Key(F13), told % 2 == 0), (happened.Input, happened.Down));
                told++;
            }
        }
        Array.Sort(times);
        Assert.Equal(keys, told);
        Assert.True(times[keys / 2] < 1, $"half of all keys took longer than {times[keys / 2]:F3} ms");
    }

    [Fact]
    public void A_reserved_combination_works_without_hook_and_thread_and_tells_its_release()
    {
        var heard = new List<string>();
        using var keys = new HotKeys((key, down) => heard.Add(key + (down ? " down" : " up")));
        keys.Use([InputId.Key(F13, KeyMods.Ctrl | KeyMods.Alt)]);
        Assert.False(keys.Taken.Any());
        Send(Ctrl, true);
        Send(Alt, true);
        Send(F13, true);
        WaitFor(() => heard.Count == 1, "the press");
        Send(F13, false);
        Send(Alt, false);
        Send(Ctrl, false);
        WaitFor(() => heard.Count == 2, "the release");
        Assert.Equal("Key:Ctrl+Alt+F13 down, Key:Ctrl+Alt+F13 up", string.Join(", ", heard));
    }

    /// <summary>Windows does not tell who pressed a reserved combination. Each of these two would hold the other one down for ever.</summary>
    [Fact]
    public void Combinations_that_stand_for_each_other_let_each_other_go()
    {
        using var loop = new InputLoop(new Host(), NoGames, Settings(Line($"Key:Ctrl+Alt+{NoKeyName}", ActionKind.SendKeys, $"Ctrl+Alt+{NoOtherKeyName}"), Line($"Key:Ctrl+Alt+{NoOtherKeyName}", ActionKind.SendKeys, $"Ctrl+Alt+{NoKeyName}")), Situation.None);
        WaitFor(() => loop.State is { HotKeys.Count: 2 }, "the profile");
        using var keys = new HotKeys(loop.HotKey);
        keys.Use(loop.State!.HotKeys);
        Send(Ctrl, true);
        Send(Alt, true);
        Send(NoKey, true);
        WaitFor(() => IsDown(NoOtherKey), "our key down");
        Send(NoKey, false);
        Send(Alt, false);
        Send(Ctrl, false);
        WaitFor(() => !IsDown(NoKey) && !IsDown(NoOtherKey) && !IsDown(Ctrl) && !IsDown(Alt), "all keys up");
    }

    /// <summary>A password manager or the speech recognition of Windows. The hook does not count their letters, so nobody may miss them. Here they are empty, so that nothing is written anywhere.</summary>
    [Fact]
    public void Text_from_another_program_is_no_sign_of_a_lost_hook()
    {
        using var loop = new InputLoop(new Host(), NoGames, Settings(Line("Key:F13", ActionKind.App, "mark")), Situation.None);
        WaitFor(() => loop.State is { Now.Profile: "Default" }, "the profile");
        Thread.Sleep(200);
        var warnings = 0;
        void Count(string line) => warnings += line.Contains("hook", StringComparison.Ordinal) ? 1 : 0;
        Log.Written += Count;
        const uint unicode = 4, up = 2;
        for (var letter = 0; letter < 10; letter++)
        {
            var input = new SentInput { Type = 1, KeyFlags = unicode };
            InputApi.SendInput(1, &input, sizeof(SentInput));
            input.KeyFlags = unicode | up;
            InputApi.SendInput(1, &input, sizeof(SentInput));
        }
        Thread.Sleep(200);
        Log.Written -= Count;
        Assert.Equal(0, warnings);
    }

    [LibraryImport("user32")]
    private static partial void NotifyWinEvent(uint what, nint window, int part, int child);

    /// <summary>Combinations of a game's profile are reserved only while the game is in front, so the thread must wake up for this and not only for keys.</summary>
    [Fact]
    public void Another_window_in_front_is_noticed_without_any_key()
    {
        const uint frontWindow = 3;
        var host = new Host();
        using var loop = new InputLoop(host, NoGames, Settings(Line("Key:F13", ActionKind.App, "mark")), Situation.None);
        WaitFor(() => loop.State is { Now.Profile: "Default" }, "the profile");
        Thread.Sleep(500);
        var before = host.Changes;
        var window = User32.CreateWindowEx(0, "STATIC", "", 0, 0, 0, 0, 0, 0, 0, 0, 0);
        NotifyWinEvent(frontWindow, window, 0, 0);
        WaitFor(() => host.Changes > before, "the notice of Windows");
        User32.DestroyWindow(window);
    }

    [Fact]
    public void A_game_that_runs_already_is_known_without_being_in_front()
    {
        using var self = Process.GetCurrentProcess();
        using var front = new FrontWatch(new Dictionary<string, Sim>(StringComparer.OrdinalIgnoreCase) { [self.ProcessName] = Sim.IRacing });
        front.Find(Sim.LeMansUltimate);
        Assert.Equal(Sim.None, front.Game);
        front.Find(Sim.IRacing);
        Assert.Equal((Sim.IRacing, Sim.None, self.ProcessName), (front.Game, front.Front, front.GameName));
    }

    [Fact]
    public void A_game_that_was_just_added_to_the_list_is_known_at_once()
    {
        using var self = Process.GetCurrentProcess();
        using var loop = new InputLoop(new Host(), NoGames, Settings(Line("Key:F13", ActionKind.App, "mark")), new Situation(Sim.IRacing));
        WaitFor(() => loop.State is { Now.Profile: "Default" }, "the profile");
        Assert.Equal((Sim.None, ""), (loop.State!.Now.Situation.Game, loop.State.Program));
        loop.Know(new Dictionary<string, Sim>(StringComparer.OrdinalIgnoreCase) { [self.ProcessName] = Sim.IRacing });
        WaitFor(() => loop.State is { Program.Length: > 0 }, "the game");
        Assert.Equal((Sim.IRacing, self.ProcessName), (loop.State!.Now.Situation.Game, loop.State.Program));
    }

    [Fact]
    public void Our_own_keys_are_not_heard_as_input()
    {
        var host = new Host();
        using var loop = new InputLoop(host, NoGames, Settings(Line("Key:F13", ActionKind.SendKeys, NoKeyName), Line($"Key:{NoKeyName}", ActionKind.App, "mark")), Situation.None);
        WaitFor(() => loop.State is { Now.Profile: "Default" }, "the profile");
        Thread.Sleep(200);
        Send(F13, true);
        WaitFor(() => IsDown(NoKey), "our key down");
        Send(F13, false);
        WaitFor(() => !IsDown(NoKey), "our key up");
        Assert.Equal("", host.All);
    }

    /// <summary>The driver gives a key a job on our page, so our own window is in front then. Windows treats that case differently.</summary>
    [Fact]
    public void Keys_are_heard_while_our_own_window_is_in_front()
    {
        const uint popup = 0x80000000, visible = 0x10000000;
        var window = User32.CreateWindowEx(0, "STATIC", "wesimracers test", popup | visible, 0, 0, 200, 100, 0, 0, Kernel32.GetModuleHandle(0), 0);
        var warnings = 0;
        void Count(string line) => warnings += line.Contains("hook", StringComparison.Ordinal) ? 1 : 0;
        Log.Written += Count;
        try
        {
            // Whoever has just used the keyboard may come to the front.
            Send(Alt, true);
            User32.SetForegroundWindow(window);
            Send(Alt, false);
            WaitFor(() => User32.GetForegroundWindow() == window, "our window in front");
            var host = new Host();
            using var loop = new InputLoop(host, NoGames, Settings(Line("Key:F13", ActionKind.App, "talk")), Situation.None);
            WaitFor(() => loop.State is { Now.Profile: "Default" }, "the profile");
            Thread.Sleep(200);
            Send(F13, true);
            WaitFor(() => host.All == "talk", "talk");
            Send(F13, false);
            WaitFor(() => host.All == "talk, talk ends", "the end of talk");

            string? heard = null;
            loop.Watch();
            loop.Listen(ListenFor.Input, (answer, _) => heard = answer);
            WaitFor(() => loop.State is { Now.Listening: ListenFor.Input }, "the question");
            Thread.Sleep(200);
            Send(F14, true);
            WaitFor(() => heard is not null, "the answer");
            // Nobody else gets it: Alt+F4 must not close the window that asks for a key.
            Assert.Equal(("Key:F14", false), (heard, IsDown(F14)));
            Send(F14, false);
            WaitFor(() => loop.State is { Now.Listening: ListenFor.Nothing }, "the end of the question");
            Assert.Equal(("talk, talk ends", 0), (host.All, warnings));
        }
        finally
        {
            Log.Written -= Count;
            User32.DestroyWindow(window);
        }
    }

    [Fact]
    public void Controllers_are_looked_for_without_disturbing_anything()
    {
        using var controllers = new Controllers((_, _, _) => { });
        controllers.Step(0);
        Assert.All(controllers.Present, controller => Assert.False(controller.IsOpen));
    }
}
