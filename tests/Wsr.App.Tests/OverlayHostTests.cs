using System.Diagnostics;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Demo;
using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Tests;

/// <summary>The real windows of the overlays.</summary>
public sealed class OverlayHostTests
{
    [Fact]
    public void Who_starts_the_app_in_the_middle_of_a_race_sees_what_belongs_to_his_game_at_once()
    {
        var race = new RaceState(NoKnowledge.Instance);
        using var host = new OverlayHost([new FuelOverlay(), new RelativeOverlay()]);
        host.Attach(race);
        host.Apply(new AppSettings());
        host.Step(0.5);
        Assert.Empty(host.Shown());

        var simulator = new RaceSimulator(DemoScript.Busy with { Sim = Sim.LeMansUltimate });
        var frame = new Frame();
        simulator.RunUntil(300, 0.5, frame, now => race.Update(now, simulator.Info));
        Assert.True(frame.Player.Driving && frame.Player.Speed > 1);
        for (var clock = 1.0; clock < 2; clock += 0.05) host.Step(clock);
        var texts = host.Shown().Select(shown => shown.Text).ToArray();
        // Both lines of Fuel are there, and the column that only iRacing has is not.
        Assert.Superset(new HashSet<string> { "FUEL", "NRG" }, texts.ToHashSet());
        Assert.DoesNotContain("iR", texts);
    }

    /// <summary>A report goes to others. How far he is behind a lap that he has bought, and its next gear, are not for them.</summary>
    [Fact]
    public void Nothing_of_a_bought_lap_is_among_the_texts_for_a_report()
    {
        var (race, simulator, frame) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Busy), new Frame());
        Overlay[] overlays = [new DeltaOverlay(), new InputsOverlay()];
        using var host = new OverlayHost(overlays);
        host.Attach(race);
        var settings = new AppSettings();
        foreach (var overlay in overlays) settings.EditOverlay(overlay.Spec).On = true;
        host.Apply(settings);
        simulator.RunUntil(300, 0.5, frame, now => race.Update(now, simulator.Info));
        var own = simulator.Track.LapOf(simulator.ClassOf(simulator.Player));
        foreach (var bought in (bool[])[false, true])
        {
            race.Target.Choose(new TargetLap(own.Length, own.Seconds.ToArray(), own.Throttle.ToArray(), own.Brake.ToArray(), own.Gear.ToArray()) { Speed = own.Speed, Bought = bought });
            for (var clock = 1.0; clock < 2; clock += 0.05) host.Step(clock + (bought ? 1 : 0));
            Assert.Equal(bought, host.Shown().Count == 0);
        }
        // He drives against his own best, and has the lap that he has bought beside it.
        race.Target.Choose(own);
        race.Target.Name(own, new TargetLap(own.Length, own.Seconds.ToArray(), own.Throttle.ToArray(), own.Brake.ToArray(), own.Gear.ToArray()) { Speed = own.Speed, Bought = true });
        Assert.Empty(host.Shown());
        Assert.NotEmpty(host.Shown(everything: true));
    }

    private sealed class Runner : Overlay
    {
        public int Pictures;
        public bool IsMoving = true;

        public override OverlaySpec Spec { get; } = new() { Id = "runner", Title = "Runner", Purpose = "", Rate = WithTheGame, FreeSize = (60, 20), OnByDefault = true, HoldsWhenBusy = false };
        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;
        public override bool Moves(OverlayContext context, OverlayStyle style) => IsMoving;
        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list) => Pictures++;
    }

    /// <summary>A picture in which nothing moves is worked out four times a second, for the case that something else has changed.</summary>
    [Fact]
    public void While_nothing_moves_in_it_the_quickest_overlay_rests()
    {
        var (race, simulator, frame, runner) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Busy), new Frame(), new Runner());
        using var host = new OverlayHost([runner]);
        host.Attach(race);
        host.Apply(new AppSettings());
        simulator.RunUntil(300, 0.5, frame, now => race.Update(now, simulator.Info));
        foreach (var (moves, fewest, most) in new[] { (true, 118, 122), (false, 7, 9), (true, 118, 122) })
        {
            (runner.IsMoving, runner.Pictures) = (moves, 0);
            for (var i = 0; i < 120; i++)
            {
                simulator.Step(1 / 60.0, frame);
                race.Update(frame, simulator.Info);
                host.Step(frame.Clock);
            }
            Assert.InRange(runner.Pictures, fewest, most);
        }
    }

    /// <summary>His lines run as smoothly as the game itself: a new picture with every one of the game, however unevenly they come. All others keep their own pace.</summary>
    [Theory]
    [InlineData(0, 1, 57, 62)]
    [InlineData(15, 1, 14, 16)]
    [InlineData(0, 2, 14, 16)]
    public void The_curve_of_the_pedals_moves_with_every_picture_of_the_game(int rate, int slower, int fewest, int most)
    {
        var (race, simulator, frame, luck) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Busy), new Frame(), new Random(2));
        Overlay[] overlays = [new InputsOverlay(), new RpmOverlay(), new WindOverlay()];
        using var host = new OverlayHost(overlays) { Slower = slower };
        host.Attach(race);
        var settings = new AppSettings();
        foreach (var overlay in overlays) settings.EditOverlay(overlay.Spec).On = true;
        settings.EditOverlay(overlays[0].Spec).Rate = rate;
        host.Apply(settings);
        simulator.RunUntil(300, 0.5, frame, now => race.Update(now, simulator.Info));
        var costs = new List<IReadOnlyList<OverlayCost>>();
        for (var (i, late) = (0, 0.0); i < 60 * 5; i++)
        {
            var next = 0.004 * luck.NextDouble();
            simulator.Step((1 / 60.0) + next - late, frame);
            late = next;
            // On a straight nothing would move, and what is the same is not painted.
            (frame.Player.Throttle, frame.Player.Steering) = (0.5f + (0.4f * MathF.Sin(i * 0.1f)), MathF.Sin(i * 0.07f));
            race.Update(frame, simulator.Info);
            // The loop comes round more often than the game has news: with a key, or a message of Windows.
            host.Step(frame.Clock);
            host.Step(frame.Clock + 0.001);
            if (costs.Count == 0 || !ReferenceEquals(costs[^1], host.Costs)) costs.Add(host.Costs);
        }
        // The first second is not a whole one.
        foreach (var second in costs.Skip(2))
        {
            Assert.InRange(second.Single(cost => cost.Id == "inputs").Pictures, fewest, most);
            Assert.All(second.Where(cost => cost.Id != "inputs"), cost => Assert.InRange(cost.Pictures, 0, 30));
        }
        Assert.True(costs.Count >= 5);
    }

    /// <summary>iRacing's first picture in the car does not say yet that he drives: what is larger in the garage stayed so for the whole stint. The table of the race is the same in the car and out of it.</summary>
    [Fact]
    public void Who_drives_never_keeps_the_size_of_the_garage_and_who_gets_out_keeps_his_table()
    {
        var race = new RaceState(NoKnowledge.Instance);
        using var host = new OverlayHost([new StandingsOverlay()]);
        host.Attach(race);
        host.Apply(new AppSettings());
        host.Step(0.5);

        var simulator = new RaceSimulator(DemoScript.Busy);
        var frame = new Frame();
        simulator.RunUntil(300, 0.5, frame, now => race.Update(now, simulator.Info));
        frame.Player.Driving = false;
        frame.Player.Speed = float.NaN;
        host.Step(1);
        Assert.True(host.Context.Garage);
        simulator.RunUntil(300.1, 0.05, frame, now => race.Update(now, simulator.Info));
        for (var clock = 1.05; clock < 2; clock += 0.05) host.Step(clock);
        Assert.False(host.Context.Garage);
        var driving = host.Shown();
        // The two other classes have a heading of their own.
        Assert.Equal(2, driving.Count(shown => shown.Text.Contains("CARS", StringComparison.Ordinal)));

        for (var clock = 2.0; clock < 8; clock += 0.05)
        {
            (frame.Player.Driving, frame.Player.Speed) = (false, float.NaN);
            host.Step(clock);
        }
        Assert.True(host.Context.Garage);
        Assert.Equal(driving, host.Shown());
    }

    /// <summary>Drivers come and go while he arranges his overlays. The window jumped back under his hand, and the old place was saved.</summary>
    [Fact]
    public void What_he_holds_in_his_hand_stays_there_while_the_table_grows()
    {
        var race = new RaceState(NoKnowledge.Instance);
        using var host = new OverlayHost([new StandingsOverlay()]);
        host.Attach(race);
        host.Apply(new AppSettings());
        host.Edit(true, "");
        var simulator = new RaceSimulator(DemoScript.Busy);
        var (frame, info) = (new Frame(), simulator.Info with { Drivers = [.. simulator.Info.Drivers.Take(12)] });
        var clock = 1.0;
        Go(3);
        var window = User32.FindWindow("wesimracers.overlay", "wesimracers Standings");
        Assert.NotEqual(0, window);
        var before = Drag(0);
        info = simulator.Info with { Version = 2 };
        var after = Drag(12);
        Assert.Equal((before.Left, before.Top), (after.Left, after.Top));
        Assert.True(after.Height > before.Height, $"{before.Height} and then {after.Height}");

        Rect32 Drag(double seconds)
        {
            // Not at an edge: there he would pull it larger.
            User32.SendMessage(window, User32.WM_LBUTTONDOWN, 1, (60 << 16) | 60);
            User32.SendMessage(window, User32.WM_MOUSEMOVE, 1, 0);
            Go(seconds);
            User32.SendMessage(window, User32.WM_LBUTTONUP, 0, 0);
            User32.GetWindowRect(window, out var place);
            return place;
        }

        void Go(double seconds)
        {
            for (var until = clock + seconds; clock < until; clock += 0.05)
            {
                simulator.Step(0.05, frame);
                (frame.Player.Driving, frame.Player.Speed) = (false, float.NaN);
                race.Update(frame, info);
                host.Step(clock);
            }
        }
    }

    /// <summary>The name lay over the first heading. Now it has a window of its own, beside the overlay and only for as long as he moves them.</summary>
    [Fact]
    public void The_name_stands_beside_an_overlay_and_goes_with_the_moving()
    {
        using var host = new OverlayHost([new FuelOverlay()]);
        host.Attach(new RaceState(NoKnowledge.Instance));
        var settings = new AppSettings();
        Placement.PlaceNew("fuel", settings.EditOverlay(new FuelOverlay().Spec), new Box(0, 0, 1024, 768), 0);
        host.Apply(settings);
        host.Edit(true, "");
        host.Step(1);
        var (overlay, name) = (Find("wesimracers Fuel"), Find("wesimracers Fuel (name)"));
        Assert.True(overlay != 0 && name != 0);
        User32.GetWindowRect(overlay, out var inner);
        User32.GetWindowRect(name, out var outer);
        Assert.True(outer.Width > inner.Width && outer.Height > inner.Height + 8, $"{outer.Width} x {outer.Height} around {inner.Width} x {inner.Height}");
        host.Edit(false, "");
        host.Step(2);
        Assert.Equal(0, Find("wesimracers Fuel (name)"));

        static nint Find(string title) => User32.FindWindow("wesimracers.overlay", title);
    }

    /// <summary>A window of another size begins with an empty picture. When nobody had seen it like that, the next picture was compared with the one before: only what was new stood there, on black.</summary>
    [Fact]
    public void After_a_size_that_nobody_saw_the_whole_table_is_painted()
    {
        var race = new RaceState(NoKnowledge.Instance);
        using var host = new OverlayHost([new StandingsOverlay()]);
        host.Attach(race);
        var settings = new AppSettings();
        settings.EditOverlay(new StandingsOverlay().Spec).ShowInGarage = false;
        settings.Look.ClickThrough = false;
        host.Apply(settings);
        var (simulator, frame, clock) = (new RaceSimulator(DemoScript.Busy), new Frame(), 1.0);
        simulator.RunUntil(300, 0.5, frame, now => race.Update(now, simulator.Info));
        Go(2, drives: true);
        Assert.Equal(0, Unpainted("Standings"));
        // In the garage the table would be larger, but he has switched it off there.
        Go(4, drives: false);
        Assert.True(host.Context.Garage);
        Go(2, drives: true);
        Assert.False(host.Context.Garage);
        Assert.Equal(0, Unpainted("Standings"));

        void Go(double seconds, bool drives)
        {
            for (var until = clock + seconds; clock < until; clock += 0.05)
            {
                simulator.Step(0.05, frame);
                if (!drives) (frame.Player.Driving, frame.Player.Speed) = (false, float.NaN);
                race.Update(frame, simulator.Info);
                host.Step(clock);
            }
        }
    }

    /// <summary>"Chat stays showing all the time even after I close the session or quit the game."</summary>
    [Fact]
    public void The_chat_comes_with_a_session_in_and_out_of_the_car_and_goes_with_the_game()
    {
        using var evening = new ChatEvening();
        Assert.False(evening.IsThere(1, plays: false));
        Assert.True(evening.IsThere(1));
        // In the garage, and as somebody who only watches.
        Assert.True(evening.IsThere(4, drives: false));
        evening.HasCar = false;
        Assert.True(evening.IsThere(4, drives: false));
        // The game closes. With the next step it is gone, and what somebody writes after that brings nothing back.
        evening.Race.GoSilent();
        Assert.False(evening.IsThere(0.05, plays: false));
        evening.Host.Context.Chat = new ChatPanel([new ChatLine("Twitch", "", "late_lucy", "are you still there?", false, false)], "", false, "", "");
        Assert.False(evening.IsThere(5, plays: false));
        // A replay from a file has no session beside it.
        var (film, frame, simulator) = (new RaceState(NoKnowledge.Instance) { IsPast = true }, new Frame(), new RaceSimulator(DemoScript.Dry));
        simulator.RunUntil(20, 0.5, frame, now => film.Update(now, simulator.Info));
        evening.Host.Follow(film, late: false, watched: -1);
        Assert.True(evening.IsThere(1, plays: false));
        evening.Host.Follow(evening.Race, late: false, watched: -1);
        Assert.False(evening.IsThere(0.05, plays: false));
        // And the next evening it is there again.
        Assert.True(evening.IsThere(1));
    }

    /// <summary>"Then does not disable any more."</summary>
    [Theory]
    [InlineData("Show in the garage")]
    [InlineData("the overlay itself")]
    [InlineData("the switch of the page Chat")]
    [InlineData("the last chat, or its login")]
    [InlineData("all overlays")]
    [InlineData("everything in the pit box")]
    public void Whatever_he_switches_off_takes_the_chat_away_with_the_next_step(string what)
    {
        using var evening = new ChatEvening();
        var (settings, chat) = (evening.Settings, evening.Chat);
        Assert.True(evening.IsThere(4, drives: false));
        switch (what)
        {
            case "Show in the garage": settings.Change(chat, Sim.IRacing, now => now.ShowInGarage = false); break;
            case "the overlay itself": settings.Change(chat, Sim.IRacing, now => now.On = false); break;
            case "the switch of the page Chat": settings.Switch(chat, false); break;
            case "the last chat, or its login": evening.Host.Context.Chat = ChatPanel.Empty; break;
            case "all overlays": evening.Host.Hidden = true; break;
            default: (settings.Look.HideInPitBox, evening.InPitBox) = (true, true); break;
        }
        evening.Host.Apply(settings.Copy());
        Assert.False(evening.IsThere(0.05, drives: false));
        Assert.False(evening.IsThere(3, drives: false));
        // Without the garage it is still there while he drives.
        Assert.Equal(what == "Show in the garage", evening.IsThere(1));
    }

    /// <summary>A button on the wheel had switched it on. From then on the switch in the settings did nothing until the next session.</summary>
    [Fact]
    public void The_switch_in_the_settings_counts_also_after_a_button_on_the_wheel()
    {
        using var evening = new ChatEvening();
        Switch(false);
        Assert.False(evening.IsThere(1));
        evening.Host.Toggle(evening.Chat.Id);
        Assert.True(evening.IsThere(1));
        // The page shows it as off, so his first click switches it on.
        Switch(true);
        Assert.True(evening.IsThere(1));
        Switch(false);
        Assert.False(evening.IsThere(0.05));
        // Another setting is no answer to the button.
        evening.Host.Toggle(evening.Chat.Id);
        evening.Settings.Look.TextSize = 1.2f;
        evening.Host.Apply(evening.Settings.Copy());
        Assert.True(evening.IsThere(1));

        void Switch(bool on)
        {
            evening.Settings.Change(evening.Chat, Sim.IRacing, now => now.On = on);
            evening.Host.Apply(evening.Settings.Copy());
        }
    }

    [Fact]
    public void Without_a_game_the_chat_is_only_there_while_he_moves_it()
    {
        using var evening = new ChatEvening();
        evening.Host.Edit(true, "");
        Assert.True(evening.IsThere(1, plays: false));
        evening.Settings.Switch(evening.Chat, false);
        evening.Host.Apply(evening.Settings.Copy());
        Assert.False(evening.IsThere(0.05, plays: false));
        evening.Settings.Switch(evening.Chat, true);
        evening.Host.Apply(evening.Settings.Copy());
        Assert.True(evening.IsThere(0.05, plays: false));
        evening.Host.Edit(false, "");
        Assert.False(evening.IsThere(0.05, plays: false));
    }

    /// <summary>One evening with the chat as it is after it was switched on, and nothing else on the screen.</summary>
    private sealed class ChatEvening : IDisposable
    {
        private readonly RaceSimulator _simulator = new(DemoScript.Busy);
        private readonly Frame _frame = new();
        private double _clock = 1;

        public ChatEvening()
        {
            Host.Attach(Race);
            Host.Context.Chat = SampleRace.Chat;
            Settings.Meet(Sim.IRacing);
            Settings.Switch(Chat, true);
            Assert.True(Settings.Overlay(Chat).ShowInGarage);
            Host.Apply(Settings.Copy());
        }

        public OverlaySpec Chat { get; } = new ChatOverlay().Spec;
        public OverlayHost Host { get; } = new([new ChatOverlay()]);
        public RaceState Race { get; } = new(NoKnowledge.Instance);
        public AppSettings Settings { get; } = new();
        public bool HasCar { get; set; } = true;
        public bool InPitBox { get; set; }

        /// <summary>Is it on the screen after so many seconds? As long as a window is there, the host does not let the race thread sleep.</summary>
        public bool IsThere(double seconds, bool plays = true, bool drives = true)
        {
            for (var until = _clock + seconds; _clock < until; _clock += 0.05)
            {
                if (plays)
                {
                    _simulator.Step(0.05, _frame);
                    if (!drives) (_frame.Player.Driving, _frame.Player.Speed) = (false, float.NaN);
                    if (!HasCar) _frame.PlayerIndex = -1;
                    _frame.Player.InPitStall = InPitBox;
                    Race.Update(_frame, _simulator.Info);
                }
                Host.Step(_clock);
            }
            return Host.WaitAtMost != uint.MaxValue;
        }

        public void Dispose() => Host.Dispose();
    }

    /// <summary>Pixels of an overlay on which nothing has ever been painted: our own black is never that dark.</summary>
    private static int Unpainted(string title)
    {
        // A window that has just been shown paints itself with its next messages.
        while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE)) User32.DispatchMessage(message);
        var window = User32.FindWindow("wesimracers.overlay", "wesimracers " + title);
        Assert.NotEqual(0, User32.GetWindowRect(window, out var place));
        using var seen = new Dib(place.Width, place.Height);
        var dc = User32.GetDC(window);
        Assert.True(Gdi32.BitBlt(seen.Dc, 0, 0, place.Width, place.Height, dc, 0, 0, Gdi32.SRCCOPY));
        _ = User32.ReleaseDC(window, dc);
        var count = 0;
        for (var y = 0; y < place.Height; y++)
            foreach (var pixel in seen.Surface.Row(y))
                if ((pixel & 0xFFFFFF) == 0) count++;
        return count;
    }

    /// <summary>Programs that start and end others together with the game do that. Before, just this one overlay was gone for the rest of the evening.</summary>
    [Fact]
    public void Whoever_asks_an_overlay_to_close_asks_the_app_to_end()
    {
        using var host = new OverlayHost([new StandingsOverlay()]);
        host.Attach(new RaceState(NoKnowledge.Instance));
        host.Apply(new AppSettings());
        host.Edit(true, "");
        host.Step(1);
        var asked = new List<AppCommand>();
        host.Clicked += asked.Add;
        // While he arranges them, the one with frame and name lies on top and is asked first.
        foreach (var title in (string[])["wesimracers Standings", "wesimracers Standings (name)"])
        {
            asked.Clear();
            var window = User32.FindWindow("wesimracers.overlay", title);
            User32.SendMessage(window, User32.WM_CLOSE, 0, 0);
            Assert.Equal([new AppCommand(CommandKind.Quit)], asked);
            Assert.NotEqual(0, window);
            Assert.Equal(window, User32.FindWindow("wesimracers.overlay", title));
        }
    }

    /// <summary>"When out of the car, the standing is showing unlimited cars, should still showing only the set number of cars."</summary>
    [Fact]
    public void Out_of_the_car_the_table_grows_with_the_field_and_never_beyond_the_rows_he_has_set()
    {
        var race = new RaceState(NoKnowledge.Instance);
        using var host = new OverlayHost([new StandingsOverlay()]);
        host.Attach(race);
        host.Apply(new AppSettings());
        var simulator = new RaceSimulator(DemoScript.Busy with { Player = 2 });
        var (frame, first) = (new Frame(), simulator.Info with { Drivers = [.. simulator.Info.Drivers.Take(4)] });
        var rows = new List<int>();
        // The session has just begun: for six seconds nothing is known about anybody. Four are there, and then all 64.
        for (var clock = 1.0; clock < 18; clock += 0.05)
        {
            simulator.Step(0.05, frame);
            (frame.Player.Driving, frame.Player.Speed) = (false, float.NaN);
            race.Update(frame, clock < 12 ? first : simulator.Info with { Version = 2 });
            host.Step(clock);
            rows.Add(host.Shown().Count(shown => shown.Text == "DEM"));
        }
        Assert.Equal((0, 4), (rows[20], rows[200]));
        // Three from the top, three ahead, he, three behind, and the first one of the two other classes.
        Assert.Equal(12, rows[^1]);
    }
}
