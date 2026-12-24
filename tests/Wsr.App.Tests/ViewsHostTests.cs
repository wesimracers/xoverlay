using Wsr.App.Host;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

public sealed class ViewsHostTests
{
    [Fact]
    public void An_overlay_is_larger_in_the_garage_and_changes_its_size_only_while_the_car_stands()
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
        // He takes over a moving car: what is on the screen stays as it is until the car stands.
        Assert.Equal((90, true), After(5, driving: true, speed: 60));
        Assert.Equal((50, false), After(0.1, driving: true, speed: 0.4f));

        (int Height, bool Garage) After(double seconds, bool driving, float speed = float.NaN)
        {
            (frame.Player.Driving, frame.Player.Speed) = (driving, speed);
            for (var end = clock + seconds; clock < end; clock += 1 / 30.0) host.Step(clock);
            return overlay.Last;
        }
    }

    private sealed class Growing : Overlay
    {
        public (int Height, bool Garage) Last { get; private set; }

        public override OverlaySpec Spec { get; } = new() { Id = "growing", Title = "Growing", Purpose = "", Rate = 30, HoldsWhenBusy = false };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (60, context.Garage ? 90 : 50);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list) => Last = (list.Height, context.Garage);
    }
}
