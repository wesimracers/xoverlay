using System.Diagnostics;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Demo;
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
        var places = new List<Box>();
        host.Moved += (_, place, _, _) => places.Add(place);
        Drag(0);
        info = simulator.Info with { Version = 2 };
        Drag(12);
        Assert.Equal((places[0].X, places[0].Y), (places[1].X, places[1].Y));
        Assert.True(places[1].Height > places[0].Height, $"{places[0].Height} and then {places[1].Height}");

        void Drag(double seconds)
        {
            // Not at an edge: there he would pull it larger.
            User32.SendMessage(window, User32.WM_LBUTTONDOWN, 1, (60 << 16) | 60);
            User32.SendMessage(window, User32.WM_MOUSEMOVE, 1, 0);
            Go(seconds);
            User32.SendMessage(window, User32.WM_LBUTTONUP, 0, 0);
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
        var (window, asked) = (User32.FindWindow("wesimracers.overlay", "wesimracers Standings"), new List<AppCommand>());
        host.Clicked += asked.Add;
        User32.SendMessage(window, User32.WM_CLOSE, 0, 0);
        Assert.Equal([new AppCommand(CommandKind.Quit)], asked);
        Assert.NotEqual(0, window);
        Assert.Equal(window, User32.FindWindow("wesimracers.overlay", "wesimracers Standings"));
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
