using Wsr.Core.Buttons;
using Wsr.Core.Settings;
using static Wsr.Core.Tests.ButtonsBench;

namespace Wsr.Core.Tests;

/// <summary>Worn buttons, two quick presses, the time of a long one, and a knob that is turned back.</summary>
public sealed class SmallButtonsTests
{
    private const string One = "Joy:wheel:Button 1", Two = "Joy:wheel:Button 2", Three = "Joy:wheel:Button 3", Eight = "Joy:wheel:Button 8";

    // ---- worn buttons ----

    /// <summary>Contact times in milliseconds: closed, open, closed, open ...</summary>
    private static ButtonsBench Contact(ButtonsBench bench, params double[] times)
    {
        for (var i = 0; i < times.Length; i++)
        {
            if (i % 2 == 0) bench.Close(One);
            else bench.Open(One);
            bench.Wait(times[i]);
        }
        return bench;
    }

    [Theory]
    [InlineData("the finger arrives", "2 1 200")]
    [InlineData("the finger leaves", "200 12 3")]
    [InlineData("in the middle of it", "90 25 110")]
    [InlineData("all the time", "1 2 1 3 80 5 40 28 60 1 2")]
    [InlineData("a quick tap", "55 3 2")]
    [InlineData("a very quick tap", "40 2 1 4 3")]
    public void A_worn_button_acts_once(string when, string contact)
    {
        double[] times = [.. contact.Split(' ').Select(double.Parse)];
        var talk = Contact(new ButtonsBench(Map(One, ActionKind.App, "talk")), times).Finish(One);
        Assert.True(talk.StartsWith("0 talk, ", StringComparison.Ordinal) && talk.EndsWith(" talk ends", StringComparison.Ordinal) && talk.Split(',').Length == 2, $"{when}: {talk}");
        Assert.Single(Contact(new ButtonsBench(Map(One, ActionKind.App, "toggle-overlay:relative")), times).Finish(One).Split(','));
    }

    [Theory]
    [InlineData(1, 6)]
    [InlineData(4, 6)]
    [InlineData(8, 8)]
    [InlineData(20, 20)]
    [InlineData(60, 10)]
    [InlineData(100, 40)]
    public void No_step_of_a_knob_is_lost(double pulse, double pause)
    {
        var bench = new ButtonsBench(Map(One, ActionKind.App, "toggle-overlay:relative"));
        Contact(bench, [.. Enumerable.Range(0, 24).Select(i => i % 2 == 0 ? pulse : pause)]);
        Assert.Equal(12, bench.Finish(One).Split(',').Length);
    }

    [Theory]
    [InlineData(8, 8)]
    [InlineData(8, 32)]
    [InlineData(20, 20)]
    [InlineData(30, 10)]
    [InlineData(50, 5)]
    public void When_the_PC_holds_its_breath_a_knob_loses_two_steps_at_most(double pulse, double pause)
    {
        for (var start = 0; start < 200; start += 7)
        {
            var bench = new ButtonsBench(Map(One, ActionKind.App, "toggle-overlay:relative"));
            Seen(bench, 1, 0, Train(4));        // it has been turned before
            Assert.InRange(Seen(bench, 1, 0, Train(12), start, pauseLasts: 40).Split(',').Length, 10, 12);
        }

        double[] Train(int steps) => [.. Enumerable.Range(0, (steps * 2) - 1).Select(i => i % 2 == 0 ? pulse : pause)];
    }

    /// <summary>
    /// A wheel tells its state a thousand times a second and is looked at every few milliseconds, so what a contact does in
    /// between arrives at one moment. Whenever we look: a finger on a worn button is one press.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void Whenever_we_look_a_finger_on_a_worn_button_is_one_press(int look)
    {
        var random = new Random(look);
        for (var tries = 0; tries < 400; tries++)
        {
            var times = new List<double>();
            // The contact opens and closes for up to four milliseconds each when the finger comes and when it goes.
            for (var i = random.Next(3); i > 0; i--) times.AddRange([random.Next(1, 4), random.Next(1, 4)]);
            times.Add(random.Next(45, 400));
            for (var i = random.Next(3); i > 0; i--) times.AddRange([random.Next(1, 5), random.Next(1, 5)]);
            var log = Seen(new ButtonsBench(Map(One, ActionKind.App, "toggle-overlay:relative")), look, random.Next(look), [.. times]);
            Assert.True(log.Split(',').Length == 1, $"{string.Join(' ', times)}: {log}");
        }
    }

    /// <summary>The same contact, but only looked at now and then: what has changed since comes all at once.</summary>
    /// <param name="pauseAt">From here on nobody looks for <paramref name="pauseLasts"/> milliseconds.</param>
    private static string Seen(ButtonsBench bench, int look, int first, double[] times, int pauseAt = -1, int pauseLasts = 0)
    {
        var (changes, at) = (new Queue<(double At, bool Closed)>(), 0.0);
        for (var i = 0; i < times.Length; at += times[i++]) changes.Enqueue((at, i % 2 == 0));
        changes.Enqueue((at, times.Length % 2 == 0));
        bench.Wait(first);
        for (var now = first; changes.Count > 0; now += look)
        {
            while (now - pauseAt is var since && !(since >= 0 && since < pauseLasts) && changes.TryPeek(out var change) && change.At <= now)
            {
                if (change.Closed) bench.Close(One);
                else bench.Open(One);
                changes.Dequeue();
            }
            bench.Wait(look);
        }
        return bench.Finish(One);
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(40, 5)]
    [InlineData(50, 1)]         // many home-made boxes: 50 ms on, off, and at once the next one
    [InlineData(60, 3)]
    [InlineData(100, 5)]
    public void A_knob_whose_pulses_follow_each_other_closely_loses_none(double pulse, double pause)
    {
        var bench = new ButtonsBench(Map(One, ActionKind.App, "toggle-overlay:relative"));
        Contact(bench, [.. Enumerable.Range(0, 16).Select(i => i % 2 == 0 ? pulse : pause)]);
        Assert.Equal(8, bench.Finish(One).Split(',').Length);
    }

    [Fact]
    public void The_first_turn_after_the_start_counts_every_step()
    {
        // A box that tells only changes: its first report is either a switch that was on, or this very press.
        var bench = new ButtonsBench(Map(One, ActionKind.App, "toggle-overlay:relative"));
        bench.Do(engine =>
        {
            bench.Contacts.WasDown(Id(One), 100);
            engine.MayBeDown(Id(One), 100);
        });
        bench.Wait(20);
        bench.Open(One);
        bench.Wait(12);
        Contact(bench, 20, 12, 20, 12);
        Assert.Equal(3, bench.Finish(One).Split(',').Length);
    }

    [Fact]
    public void A_press_is_never_late_and_a_release_by_less_than_a_blink()
    {
        var bench = new ButtonsBench(Send(One, "F13"));
        Assert.Equal("0 +F13", bench.Close(One));
        bench.Wait(300);
        Assert.Equal("0 +F13", bench.Open(One));
        bench.Wait(300);
        Assert.Equal("0 +F13, 330 -F13", bench.Log);
        Assert.Equal(double.PositiveInfinity, bench.Contacts.NextDue);
    }

    [Fact]
    public void Two_real_presses_stay_two_however_quick_the_finger_is()
    {
        var bench = new ButtonsBench(Map(One, ActionKind.App, "toggle-overlay:relative"));
        Assert.Equal(3, Contact(bench, 70, 45, 75, 40, 80, 45).Finish(One).Split(',').Length);
    }

    [Fact]
    public void A_switch_that_was_on_already_goes_off_once()
    {
        var bench = new ButtonsBench(Send(One, "L", tap: true), Send(One, "K", when: Trigger.Release));
        bench.Do(engine =>
        {
            bench.Contacts.WasDown(Id(One), double.NegativeInfinity);
            engine.WasDown(Id(One), 100);
        });
        bench.Open(One);
        bench.Wait(2);
        bench.Close(One);
        bench.Wait(1);
        bench.Open(One);
        bench.Wait(500);
        Assert.Equal("33 +K, 93 -K", bench.Log);
    }

    // ---- pressed twice ----

    private static ButtonsBench ThreeJobs() => new(Send(One, "F13"), Send(One, "F14", when: Trigger.LongPress), Send(One, "F15", when: Trigger.DoublePress), Send(Eight, "F20"));

    [Fact]
    public void One_button_can_do_three_things()
    {
        Assert.Equal("330 +F13, 390 -F13", ThreeJobs().Click(One));
        Assert.Equal("500 +F14, 900 -F14", ThreeJobs().Click(One, 900));
        Assert.Equal("200 +F15, 280 -F15", Twice(ThreeJobs(), 120));
        Assert.Equal("200 +F15, 1700 -F15", Twice(ThreeJobs(), 120, second: 1500));
    }

    private static string Twice(ButtonsBench bench, double between, double second = 80)
    {
        bench.Press(One);
        bench.Wait(80);
        bench.Release(One);
        bench.Wait(between);
        return bench.Click(One, second);
    }

    [Fact]
    public void Two_slow_presses_are_two_presses() => Assert.Equal("330 +F13, 390 -F13, 710 +F13, 770 -F13", Twice(ThreeJobs(), 300));

    [Fact]
    public void A_third_quick_press_begins_anew()
    {
        var bench = ThreeJobs();
        foreach (var _ in (int[])[1, 2, 3])
        {
            bench.Press(One);
            bench.Wait(60);
            bench.Release(One);
            bench.Wait(60);
        }
        bench.Wait(1000);
        Assert.Equal("120 +F15, 180 -F15, 550 +F13, 610 -F13", bench.Log);
    }

    [Fact]
    public void Another_button_ends_the_waiting_so_everything_happens_in_its_order()
    {
        var bench = ThreeJobs();
        bench.Press(One);
        bench.Wait(80);
        bench.Release(One);
        bench.Wait(20);
        bench.Press(Eight);
        Assert.Equal("100 +F13, 100 +F20", bench.Log);
        bench.Wait(1000);
        Assert.Equal("160 -F13", bench.Log);
    }

    [Fact]
    public void Without_a_long_job_a_held_button_still_holds_its_key()
    {
        var bench = new ButtonsBench(Send(One, "F13"), Send(One, "F15", when: Trigger.DoublePress));
        Assert.Equal("250 +F13, 2000 -F13", bench.Click(One, 2000));
        Assert.Equal("", new ButtonsBench(Send(One, "F15", when: Trigger.DoublePress)).Click(One, 2000));
    }

    [Fact]
    public void Nobody_waits_who_has_no_second_job() => Assert.Equal("0 +F20, 80 -F20", ThreeJobs().Click(Eight));

    [Fact]
    public void A_waiting_press_is_forgotten_with_its_controller_its_profile_and_the_lock_screen()
    {
        foreach (var gone in (Action<ButtonsBench>[])[bench => bench.Do(engine => engine.Lost("wheel", 100.1)), bench => bench.Use(new ButtonProfile()), bench => bench.Do(engine => engine.KeysUp(100.1))])
        {
            var bench = ThreeJobs();
            bench.Press(One);
            bench.Wait(80);
            bench.Release(One);
            gone(bench);
            bench.Wait(1000);
            Assert.Equal("", bench.Log);
            Assert.Equal(double.PositiveInfinity, bench.Engine.NextDue);
        }
    }

    [Fact]
    public void A_worn_button_is_not_pressed_twice() => Assert.Equal("388 +F13, 448 -F13", Contact(ThreeJobs(), 2, 1, 80, 15, 10).Finish(One));

    [Fact]
    public void A_mouse_wheel_has_no_second_press() =>
        Assert.Equal("A mouse wheel cannot be pressed twice.", ButtonCheck.Problem(Send("Mouse:WheelUp", "F13", when: Trigger.DoublePress), new ButtonSettings()));

    // ---- the time of a long press ----

    [Theory]
    [InlineData(300, "300 +F14, 400 -F14")]
    [InlineData(800, "400 +F13, 460 -F13")]
    [InlineData(0, "200 +F14, 400 -F14")]
    public void The_driver_says_how_long_a_long_press_is(int milliseconds, string expected)
    {
        var profile = new ButtonProfile { Mappings = [Send(One, "F13"), Send(One, "F14", when: Trigger.LongPress)] };
        Assert.Equal(expected, new ButtonsBench(new ButtonSettings { Always = [], Profiles = [profile], LongPressMilliseconds = milliseconds }).Click(One, 400));
    }

    // ---- a knob turned back ----

    private static string Turn(ButtonsBench bench, params string[] steps)
    {
        foreach (var step in steps)
        {
            bench.Close(step);
            bench.Wait(8);
            bench.Open(step);
            bench.Wait(8);
        }
        bench.Wait(2000);
        return bench.Log;
    }

    /// <summary>The knob has been turned in both directions before, so its pulses are known.</summary>
    private static ButtonsBench Knob(string up, string down, params Mapping[] more)
    {
        var bench = new ButtonsBench([Send(One, up), Send(Two, down), .. more]);
        Turn(bench, One);
        Turn(bench, Two);
        return bench;
    }

    [Theory]
    [InlineData("1 1 1 2 2", "F13", "F14", "+F13 -F13")]                 // three up and two down is one up: the others never leave
    [InlineData("2 2 1 1", "F13", "F14", "+F14 +F13 -F14 -F13")]
    [InlineData("1 1 2 1 2 1", "F13", "F14", "+F13 -F13 +F13 -F13")]
    [InlineData("1 1 1 2 2", "Ctrl+1", "Ctrl+2", "+Ctrl +1 -1 -Ctrl")]
    [InlineData("1 2", "F13", "F14", "+F13 +F14 -F13 -F14")]
    public void Turning_back_takes_the_steps_that_still_wait(string turns, string up, string down, string expected)
    {
        var log = Turn(Knob(up, down), [.. turns.Split(' ').Select(way => way == "1" ? One : Two)]);
        Assert.Equal(expected, string.Join(' ', log.Split(", ").Select(entry => entry[(entry.IndexOf(' ', StringComparison.Ordinal) + 1)..])));
    }

    /// <summary>Real ones give 30 to 60 ms. No finger presses a button again after such a short time, so that tells what they are.</summary>
    [Theory]
    [InlineData(30, 10)]
    [InlineData(50, 5)]
    [InlineData(60, 5)]
    public void A_knob_with_long_pulses_can_be_turned_back_too(double pulse, double pause)
    {
        var bench = new ButtonsBench(Send(One, "F13"), Send(Two, "F14"));
        Turn(One, 4);
        Turn(Two, 4);
        bench.Wait(2000);
        _ = bench.Log;
        Turn(One, 8);
        Turn(Two, 2);
        bench.Wait(2000);
        var log = bench.Log;
        var (up, down) = (log.Split("+F13").Length - 1, log.Split("+F14").Length - 1);
        Assert.True(up - down == 6 && up + down < 10, log);

        void Turn(string way, int steps)
        {
            for (; steps > 0; steps--)
            {
                bench.Close(way);
                bench.Wait(pulse);
                bench.Open(way);
                bench.Wait(pause);
            }
        }
    }

    [Fact]
    public void A_mouse_wheel_turned_back_takes_its_steps_back_too() =>
        Assert.Equal("0 +F5, 60 -F5", Turn(new ButtonsBench(Send("Mouse:WheelUp", "F5"), Send("Mouse:WheelDown", "F6")), "Mouse:WheelUp", "Mouse:WheelUp", "Mouse:WheelDown"));

    [Theory]
    [InlineData(45)]
    [InlineData(90)]
    [InlineData(400)]
    public void A_button_beside_the_knob_never_loses_its_press(double finger)
    {
        var bench = new ButtonsBench(Send(One, "F13"), Send(Two, "F14"));
        Contact(Two, finger, 200, finger, 200);
        _ = bench.Log;
        Contact(One, 8, 8, 8, 8, 8, 8, 8, 8);
        Contact(Two, finger, 2000);
        Assert.Contains("+F14", bench.Log, StringComparison.Ordinal);

        void Contact(string button, params double[] times)
        {
            for (var i = 0; i < times.Length; bench.Wait(times[i++]))
            {
                if (i % 2 == 0) bench.Close(button);
                else bench.Open(button);
            }
        }
    }

    [Fact]
    public void Fingers_on_neighbouring_buttons_are_no_knob()
    {
        // The second one waits for the modifier of the first. That does not make it a knob.
        var bench = new ButtonsBench(Send(One, "Ctrl+1"), Send(Two, "Alt+2"), Send(Three, "Shift+3"));
        var log = Turn(bench, One, Two, Three);
        foreach (var key in (string[])["+1", "+2", "+3"]) Assert.Contains(key, log, StringComparison.Ordinal);
        Assert.Contains("+F15", Turn(new ButtonsBench(Send(One, "F13"), Send(Three, "F15")), One, One, Three), StringComparison.Ordinal);
        var chat = Map(One, ActionKind.TypeText, "thanks");
        chat.Action.Enter = true;
        Assert.Contains("+Enter", Turn(new ButtonsBench(chat, Send(Two, "F14")), One, Two), StringComparison.Ordinal);
    }

    [Fact]
    public void Who_waits_behind_a_step_that_was_taken_back_gets_his_turn()
    {
        var bench = Knob("Ctrl+1", "Ctrl+2", Send(Eight, "Alt+8"));
        Assert.Contains("+8", Turn(bench, One, One, Eight, Two), StringComparison.Ordinal);
    }

    // ---- all of it together ----

    [Fact]
    public void Nothing_ever_stays_down_with_worn_buttons_either()
    {
        var random = new Random(20261224);
        string[] inputs = [One, Two, Three, "Mouse:X1", "Key:F13"];
        for (var evening = 0; evening < 40; evening++)
        {
            var profile = new ButtonProfile();
            foreach (var input in inputs)
                foreach (var when in Enum.GetValues<Trigger>())
                    if (random.Next(2) == 0) profile.Mappings.Add(random.Next(4) switch { 0 => Map(input, ActionKind.App, "talk", when: when), 1 => Map(input, ActionKind.ShiftHold, "1", when: when), _ => Send(input, random.Next(2) == 0 ? "Ctrl+1" : "W", when: when) });
            var bench = new ButtonsBench(new ButtonSettings { Always = [], Profiles = [profile] });
            for (var step = 0; step < 400; step++)
            {
                var input = inputs[random.Next(inputs.Length)];
                if (random.Next(2) == 0) bench.Close(input);
                else bench.Open(input);
                bench.Wait(random.Next(4) == 0 ? random.Next(1, 700) : random.Next(1, 12));
            }
            foreach (var input in inputs) bench.Open(input);
            bench.Wait(3000);
            Assert.Empty(bench.Down);
            Assert.Equal((0, 0), (bench.Talking, bench.Engine.Layer));
            Assert.Equal((double.PositiveInfinity, double.PositiveInfinity), (bench.Engine.NextDue, bench.Contacts.NextDue));
        }
    }
}
