using System.Diagnostics;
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

/// <summary>Real keys on a real Windows. Uses keys that no keyboard has, and one number that is no key at all, so nothing else on the PC reacts.</summary>
[Collection(OneKeyboard.Name)]
public sealed unsafe class InputTests
{
    private const string NoKeyName = "VK0xE8";
    private const int F13 = 0x7C, F14 = 0x7D, F15 = 0x7E, NoKey = 0xE8, Ctrl = 0xA2, Alt = 0xA4;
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
        public string All { get { lock (Said) return string.Join(", ", Said); } }
        public void Do(AppCommand command) { lock (Said) Said.Add(command + (command.Released ? " ends" : "")); }
        public void Changed() { }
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

    [Fact]
    public void Controllers_are_looked_for_without_disturbing_anything()
    {
        using var controllers = new Controllers((_, _, _) => { });
        controllers.Step(0);
        Assert.All(controllers.Present, controller => Assert.False(controller.IsOpen));
    }
}
