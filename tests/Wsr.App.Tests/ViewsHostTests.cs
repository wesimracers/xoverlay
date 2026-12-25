using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Tests;

public sealed class ViewsHostTests
{
    [Fact]
    public void An_overlay_is_larger_in_the_garage_and_never_changes_its_size_while_he_drives()
    {
        var overlay = new Growing();
        using var host = new OverlayHost([overlay]);
        var (race, frame) = (new RaceState(NoKnowledge.Instance), new Frame());
        host.Attach(race);
        var simulator = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp, 2)], Player = 0, Formation = 10 });
        simulator.RunUntil(40, 0.25, frame, _ => race.Update(frame, simulator.Info));
        host.Apply(new AppSettings { Overlays = { [overlay.Spec.Id] = new OverlaySettings { On = true, ShowInGarage = true } } });
        var clock = 100.0;

        Assert.Equal((50, false), After(1, driving: true, speed: 60));
        // Out of the car for a moment only: a picture without the driver may be a hiccup.
        Assert.Equal((50, false), After(1, driving: false));
        Assert.Equal((90, true), After(2, driving: false));
        Assert.Equal((50, false), After(0.1, driving: true, speed: 0));
        // The computer drives on for him: it is still a race.
        Assert.Equal((50, false), After(5, driving: false, speed: 60));
        Assert.Equal((90, true), After(3, driving: false));
        // He is in a moving car at once, as when the app is started in the middle of a race. The table of the garage would hide the
        // track until his next stop: that is worse than the one picture that the game loses now.
        Assert.Equal((50, false), After(0.1, driving: true, speed: 60));
        // From then on everything waits until the car stands: somebody joins, and the table wants another row.
        overlay.Driving = 55;
        race.Update(frame, simulator.Info with { Version = simulator.Info.Version + 1 });
        Assert.Equal((50, false), After(5, driving: true, speed: 60));
        Assert.Equal((55, false), After(0.1, driving: true, speed: 0.4f));

        (int Height, bool Garage) After(double seconds, bool driving, float speed = float.NaN)
        {
            (frame.Player.Driving, frame.Player.Speed) = (driving, speed);
            for (var end = clock + seconds; clock < end; clock += 1 / 30.0) host.Step(clock);
            return overlay.Last;
        }
    }

    /// <summary>In Le Mans Ultimate the driver has put it somewhere else. The window itself tells where it is.</summary>
    [Fact]
    public void Each_game_has_the_overlay_where_the_driver_has_put_it_there()
    {
        var overlay = new Growing();
        using var host = new OverlayHost([overlay]);
        var race = new RaceState(NoKnowledge.Instance);
        host.Attach(race);
        var settings = new AppSettings { Overlays = { [overlay.Spec.Id] = new OverlaySettings { On = true, Placed = true, X = 40, Y = 60, ShowInGarage = true } } };
        settings.Meet(Sim.IRacing);
        settings.Meet(Sim.LeMansUltimate);
        settings.Change(overlay.Spec, Sim.LeMansUltimate, now => (now.X, now.Y) = (300, 200));
        host.Apply(settings);
        var (clock, session) = (100.0, 0);

        Assert.Equal((40, 60), In(Sim.IRacing));
        Assert.Equal((300, 200), In(Sim.LeMansUltimate));
        Assert.Equal((40, 60), In(Sim.IRacing));

        // He arranges Le Mans Ultimate while iRacing runs, and what he drops belongs to the game he arranges.
        host.Edit(true, AppCommand.PlacesOf(Sim.LeMansUltimate));
        Assert.Equal(((300, 200), Sim.LeMansUltimate), (Where(), host.Game));
        // Rows and columns are others there, so he sees an invented race of that game as soon as one has been driven.
        for (var tries = 0; tries < 600 && overlay.Shown != (Sim.LeMansUltimate, Sim.LeMansUltimate); tries++, Where()) Thread.Sleep(50);
        Assert.Equal((Sim.LeMansUltimate, Sim.LeMansUltimate), overlay.Shown);
        host.Edit(false, "");
        Assert.Equal(((40, 60), Sim.IRacing), (Where(), host.Game));
        Assert.Equal((Sim.IRacing, Sim.IRacing), overlay.Shown);

        // He forgets "Done moving" there and starts iRacing: what he drags now belongs to the game he sees.
        Assert.Equal((300, 200), In(Sim.LeMansUltimate));
        host.Edit(true, AppCommand.PlacesOf(Sim.LeMansUltimate));
        Assert.Equal(((40, 60), Sim.IRacing), (In(Sim.IRacing), host.Game));
        host.Edit(false, "");

        // A layout that comes in both games has the places of each one as well.
        settings = settings.Copy();
        settings.Layouts.Add(new LayoutSettings { Name = "Night" });
        settings.FixedLayout = "Night";
        settings.Change(overlay.Spec, Sim.LeMansUltimate, now => now.X = 500, settings.Layouts[0]);
        host.Apply(settings);
        Assert.Equal(((40, 60), (500, 200), (40, 60)), (In(Sim.IRacing), In(Sim.LeMansUltimate), In(Sim.IRacing)));
        host.Edit(true, AppCommand.PlacesOf(Sim.LeMansUltimate, "Night"));
        Assert.Equal(((500, 200), Sim.LeMansUltimate, "Night"), (Where(), host.Game, host.Layout?.Name));
        host.Edit(false, "");

        (int, int) In(Sim game)
        {
            var (simulator, frame) = (new RaceSimulator(DemoScript.Dry with { Sim = game, Field = [(DemoScript.Gtp, 2)], Player = 0, Formation = 10 }), new Frame());
            session++;
            simulator.RunUntil(40, 0.25, frame, _ =>
            {
                frame.SessionId = session;
                race.Update(frame, simulator.Info with { SessionId = session });
            });
            frame.Player.Driving = true;
            return Where();
        }

        (int, int) Where()
        {
            for (var end = clock + 1; clock < end; clock += 1 / 30.0) host.Step(clock);
            User32.GetWindowRect(User32.FindWindow("wesimracers.overlay", "wesimracers Growing"), out var place);
            return (place.Left, place.Top);
        }
    }

    /// <summary>Out of a file that was written by hand or is damaged. The overlays after it would be missing too.</summary>
    [Fact]
    public void A_senseless_size_makes_no_window_larger_than_the_screen()
    {
        var (map, after) = (new MapOverlay(), new Growing());
        using var host = new OverlayHost([map, after]);
        host.Attach(new RaceState(NoKnowledge.Instance));
        host.Apply(new AppSettings { Overlays = { [map.Spec.Id] = new OverlaySettings { On = true, Width = 300, Height = 300 }, [after.Spec.Id] = new OverlaySettings { On = true, X = 50, Placed = true } } });
        host.Edit(true, "");
        for (var clock = 100.0; clock < 101; clock += 1 / 30.0) host.Step(clock);
        host.Apply(new AppSettings { Overlays = { [map.Spec.Id] = new OverlaySettings { On = true, Width = int.MaxValue, Height = int.MaxValue }, [after.Spec.Id] = new OverlaySettings { On = true, X = 90, Placed = true } } });
        host.Step(102);
        User32.GetWindowRect(User32.FindWindow("wesimracers.overlay", $"wesimracers {map.Spec.Title}"), out var large);
        User32.GetWindowRect(User32.FindWindow("wesimracers.overlay", "wesimracers Growing"), out var other);
        var screen = Windows.Screens.Primary(Windows.Screens.All()).Area;
        Assert.Equal((screen.Width, screen.Height, 90), (large.Right - large.Left, large.Bottom - large.Top, other.Left));
    }

    private sealed class Growing : Overlay
    {
        public int Driving { get; set; } = 50;
        public (int Height, bool Garage) Last { get; private set; }
        /// <summary>The game whose race it has drawn, and the one it was measured for.</summary>
        public (Sim Drawn, Sim Measured) Shown { get; private set; }

        public override OverlaySpec Spec { get; } = new() { Id = "growing", Title = "Growing", Purpose = "", Rate = 30, HoldsWhenBusy = false };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (60, context.Garage ? 90 : Driving);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list) => (Last, Shown) = ((list.Height, context.Garage), (context.Race.Info.Sim, style.Info.Sim));
    }
}
