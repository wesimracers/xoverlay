using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>His words: "need a damage widget to show the car and what is damage", "a sector widget similar to iracing", and "a sound alarm for the alert of car stop less than 5 secs".</summary>
public sealed class DamageAndSplitsTests
{
    private const float G = 9.81f;

    private static TrackEvening Evening(Sim sim = Sim.IRacing) => new(TrackEvening.Alone(DemoScript.Gtp) with { Sim = sim }, perSecond: 60);

    /// <summary>A push for a twentieth of a second, as a car feels it.</summary>
    private static void Push(TrackEvening evening, float along, float across)
    {
        evening.Edit = frame => (frame.Player.LongAccel, frame.Player.LatAccel) = (along, across);
        evening.Run(evening.Truth.Time + 0.05);
        evening.Edit = null;
        evening.Run(evening.Truth.Time + 1.5);
    }

    [Theory]
    [InlineData(-15, 0, CarSide.Front)]
    [InlineData(15, 0, CarSide.Rear)]
    [InlineData(0, 15, CarSide.Right)]      // pushed to the left: he was hit at the right
    [InlineData(0, -15, CarSide.Left)]
    [InlineData(-12, 12, CarSide.FrontRight)]
    [InlineData(-12, -12, CarSide.FrontLeft)]
    [InlineData(12, 12, CarSide.RearRight)]
    [InlineData(12, -12, CarSide.RearLeft)]
    public void The_side_of_a_hit_is_where_the_car_is_pushed_away_from(float along, float across, CarSide side)
    {
        var evening = Evening();
        evening.Run(40);
        Push(evening, along * G, across * G);
        var damage = evening.Race.Damage;
        Assert.Equal(HitStrength.Hard, damage[side]);
        Assert.Equal([side], Enum.GetValues<CarSide>().Where(one => damage[one] != HitStrength.None));
        Assert.Equal(BodyState.Unknown, damage.Body);
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Two_quick_laps_with_hard_braking_are_no_hit(Sim sim)
    {
        var evening = Evening(sim);
        evening.RunLaps(2, _ => Assert.False(evening.Race.Damage.WasHit));
    }

    [Fact]
    public void A_light_hit_is_told_from_a_hard_one_and_a_repair_takes_all_of_them_away()
    {
        var evening = Evening();
        evening.Run(40);
        Push(evening, 0, 7 * G);
        Assert.Equal(HitStrength.Light, evening.Race.Damage[CarSide.Right]);
        Push(evening, 0, 20 * G);
        Assert.Equal(HitStrength.Hard, evening.Race.Damage[CarSide.Right]);
        // While the crew works it is still there.
        evening.Edit = frame => (frame.Player.InPitStall, frame.Player.RepairSeconds) = (true, 12);
        evening.Run(evening.Truth.Time + 1);
        Assert.True(evening.Race.Damage.WasHit);
        evening.Edit = frame => (frame.Player.InPitStall, frame.Player.RepairSeconds) = (true, 0);
        evening.Run(evening.Truth.Time + 1);
        Assert.False(evening.Race.Damage.WasHit);
    }

    [Fact]
    public void Whoever_drives_on_before_the_crew_is_ready_keeps_the_rest()
    {
        var evening = Evening();
        evening.Run(40);
        Push(evening, -20 * G, 0);
        evening.Edit = frame => (frame.Player.InPitStall, frame.Player.RepairSeconds) = (true, 12);
        evening.Run(evening.Truth.Time + 1);
        evening.Edit = null;
        evening.Run(evening.Truth.Time + 1);
        Assert.True(evening.Race.Damage.WasHit);
    }

    [Fact]
    public void A_game_that_says_the_body_is_sound_is_believed()
    {
        var evening = Evening(Sim.LeMansUltimate);
        evening.Edit = frame => frame.Known |= KnownFacts.BodyDamage;
        evening.Run(40);
        evening.Edit = frame =>
        {
            frame.Known |= KnownFacts.BodyDamage;
            (frame.Player.LongAccel, frame.Player.Trouble) = (-20 * G, CarTrouble.BodyDamage);
        };
        evening.Run(evening.Truth.Time + 0.05);
        Assert.Equal((BodyState.Damaged, true), (evening.Race.Damage.Body, evening.Race.Damage.WasHit));
        evening.Edit = frame => frame.Known |= KnownFacts.BodyDamage;
        evening.Run(evening.Truth.Time + 0.5);
        Assert.Equal((BodyState.Sound, false), (evening.Race.Damage.Body, evening.Race.Damage.WasHit));
    }

    /// <summary>As in his race at Daytona on 1 January 2027: four touches, two of them with a dent, and hardly a push.</summary>
    [Fact]
    public void Where_LMU_says_that_something_has_hit_the_car_the_dent_is()
    {
        var me = new FakeCar { Slot = 3, Driver = "Me", Vehicle = "Mine 2026 #7:LM", IsPlayer = true, Control = 0, Distance = 1000, Laps = 4, Speed = 30, Fuel = 60 };
        var game = new FakeGame(Sim.LeMansUltimate);
        game.Cars.Add(me);
        var race = new RaceState(NoKnowledge.Instance);
        HitStrength[] Hits(double seconds = 0.1)
        {
            for (var at = 0.0; at < seconds; at += 0.02)
            {
                me.Distance += me.Speed * 0.02;
                game.Step(0.02);
                game.Frame.Clock = game.Now;
                race.Update(game.Frame, game.Reader.Info);
            }
            return [.. Enum.GetValues<CarSide>().Select(side => race.Damage[side])];
        }
        void Touch(double left, double back) => (me.ImpactAt, me.Impact, me.ImpactLeft, me.ImpactBack) = (game.Clock, 1239, left, back);

        Assert.All(Hits(1), hit => Assert.Equal(HitStrength.None, hit));
        Touch(-1.07, -0.5);                                     // no dent: the car is as good as before
        Assert.All(Hits(8), hit => Assert.Equal(HitStrength.None, hit));
        Touch(-1.04, -1.96);
        me.Dents[7] = 1;
        Assert.Equal([0, HitStrength.Light, 0, 0, 0, 0, 0, 0], Hits());
        Hits(8);
        Touch(1.04, 0);
        Hits();
        me.Dents[2] = 2;                                        // the dent comes a moment later
        Assert.Equal([0, HitStrength.Light, 0, 0, 0, 0, HitStrength.Hard, 0], Hits());
        me.Dents[2] = 0;
        Assert.Equal([0, HitStrength.Light, 0, 0, 0, 0, 0, 0], Hits());
        me.Dents[7] = 0;
        Assert.All(Hits(), hit => Assert.Equal(HitStrength.None, hit));
    }

    /// <summary>His words: "side bars show many times on qualification". LMU's online qualifying is private, but the others have a place on the road.</summary>
    [Theory]
    [InlineData(5, 2, true)]
    [InlineData(5, 0, false)]       // at home against the computer they are really there
    [InlineData(1, 2, false)]
    [InlineData(10, 2, false)]
    public void In_a_private_qualifying_nobody_is_beside_him(int session, byte network, bool isAlone)
    {
        var me = new FakeCar { Slot = 3, Driver = "Me", Vehicle = "Mine 2026 #7:LM", IsPlayer = true, Control = 0, Distance = 1000, Laps = 4, Speed = 50, Fuel = 60 };
        var other = new FakeCar { Slot = 9, Driver = "Other", Vehicle = "Other 2026 #9:LM", Distance = 1000, Laps = 4, Speed = 50, X = 2.4 };
        var game = new FakeGame(Sim.LeMansUltimate) { Network = network, Session = session };
        game.Cars.AddRange([me, other]);
        var race = new RaceState(NoKnowledge.Instance);
        for (var i = 0; i < 20; i++)
        {
            (me.Distance, other.Distance) = (me.Distance + 1, other.Distance + 1);
            game.Step(0.02);
            game.Frame.Clock = game.Now;
            race.Update(game.Frame, game.Reader.Info);
        }
        Assert.Equal((isAlone, isAlone), (race.Session.Alone, game.Frame.Player.Beside == SideBySide.Clear));
    }

    /// <summary>As in his race at Navarra: iRacing says only that something should be repaired, and on every straight he has to hold the wheel a little to the left.</summary>
    [Theory]
    [InlineData(3, -12, HitStrength.Light, 0)]
    [InlineData(6, 12, HitStrength.Hard, 1)]
    [InlineData(-6, -12, HitStrength.Hard, 0)]
    [InlineData(0.5f, -12, HitStrength.None, 0)]
    public void Who_has_to_hold_against_it_on_a_straight_has_a_bent_wheel(float degrees, float across, HitStrength strength, int wheel)
    {
        var evening = Evening();
        evening.RunLaps(2, _ => Assert.False(evening.Race.Damage.IsBent));
        Push(evening, 0, across * G);
        evening.Edit = frame => (frame.Player.OptionalRepairNeeded, frame.Player.Steering) = (true, frame.Player.Steering + float.DegreesToRadians(degrees));
        evening.RunLaps(4);
        var damage = evening.Race.Damage;
        Assert.Equal(Enumerable.Range(0, 4).Select(one => one == wheel ? strength : HitStrength.None), Enumerable.Range(0, 4).Select(damage.Bent));
        evening.Edit = null;
        evening.Run(evening.Truth.Time + 1);
        Assert.False(damage.IsBent);
    }

    [Fact]
    public void Numbers_that_run_never_stand_still_while_he_brakes() =>
        Assert.All((Overlay[])[new SplitsOverlay(), new DeltaOverlay(), new RelativeOverlay()], overlay => Assert.False(overlay.Spec.HoldsWhenBusy));

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void The_running_sector_counts_from_its_own_beginning(Sim sim)
    {
        var evening = Evening(sim);
        evening.RunLaps(2.05);
        var (sectors, seen, last) = (evening.Race.Sectors, new HashSet<int>(), (Sector: -1, Elapsed: 0f));
        evening.RunLaps(2.95, _ =>
        {
            var (now, elapsed) = (sectors.Current(evening.Race.Me), sectors.Elapsed);
            if (now < 0 || float.IsNaN(elapsed)) return;
            if (now != last.Sector) Assert.InRange(elapsed, 0, seen.Count == 0 ? 60 : 0.5f);
            else Assert.True(elapsed >= last.Elapsed);
            last = (now, elapsed);
            seen.Add(now);
        });
        Assert.Equal(3, seen.Count);
    }

    /// <summary>His words: "only latest 3 show", and "after sector cross point is done still showing the value for the past 2 ones, keeping the 1 on live".</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void A_driven_sector_keeps_its_time_and_its_difference_until_newer_ones_push_it_out(Sim sim)
    {
        var evening = Evening(sim);
        evening.RunLaps(3.02);
        var (sectors, told, before, settledAt, lost) = (evening.Race.Sectors, 0, new DrivenSector[2], evening.Race.Now, float.NaN);
        evening.RunLaps(5.98, _ =>
        {
            var driven = sectors.Driven;
            Assert.True(driven.Length >= 2);
            // The running one is the next after the newest, and below it the one before.
            Assert.Equal((sectors.Current(evening.Race.Me), driven[0].Sector), ((driven[0].Sector + 1) % sectors.Count, (driven[1].Sector + 1) % sectors.Count));
            Assert.All(driven[..2].ToArray(), one => Assert.True(one.Time > 1 && !float.IsNaN(one.AgainstLap)));
            // The live row runs on without a hole, and without a leap at the line.
            if (driven[0].Sector == before[0].Sector && evening.Race.Now - settledAt > 0.1)
            {
                Assert.False(float.IsNaN(sectors.Elapsed) || float.IsNaN(sectors.LostNow));
                if (!float.IsNaN(lost)) Assert.InRange(sectors.LostNow - lost, -0.15f, 0.15f);
                lost = sectors.LostNow;
            }
            else lost = float.NaN;
            if (driven[0].Sector != before[0].Sector) (settledAt, told) = (evening.Race.Now, told + 1);
            // The game may still say the exact time; from then on nothing changes, also when the lap becomes the best one.
            else if (evening.Race.Now - settledAt > 12) Assert.Equal(before, driven[..2].ToArray());
            driven[..2].CopyTo(before);
        });
        Assert.True(told >= 8);
    }

    /// <summary>"add on Sectors above Best the Est. that give you the estimate lap time".</summary>
    [Fact]
    public void Above_the_best_lap_stands_what_this_one_will_be()
    {
        var stage = new ViewsStage(900);
        var overlay = new SplitsOverlay();
        var words = ViewsStage.Texts(stage.Draw(overlay, stage.Style(overlay))).ToList();
        string[] lines = ["Last", "Est.", "Best", "Optimum"];
        Assert.Equal(lines, words.Where(lines.Contains));
        Assert.Contains(Format.LapTime(new char[14], stage.Race.Delta.Predicted(DeltaAgainst.SessionBest)).ToString(), words);
    }

    [Fact]
    public void Sectors_are_as_large_on_every_track()
    {
        var spec = new SplitsOverlay().Spec;
        Assert.Equal(3, Assert.IsType<NumberOption>(spec.Options.Single(option => option.Id == "rows")).Default);
    }

    [Fact]
    public void The_alarm_sounds_once_for_each_stopped_car_and_only_when_it_is_near()
    {
        var evening = new TrackEvening(DemoScript.Busy);
        var (alarm, told) = (new StoppedCarAlarm(), new List<(double At, float Seconds)>());
        var danger = false;
        evening.Run(1800, _ =>
        {
            var hazards = evening.Race.Traffic.Hazards;
            var near = float.NaN;
            foreach (var item in hazards) if (item.Hazard == HazardKind.StoppedCar && item.Seconds < 5 && float.IsNaN(near)) near = item.Seconds;
            danger |= near >= 0.7f;
            if (alarm.IsDue(evening.Race)) told.Add((evening.Race.Now, near));
        });
        Assert.Equal(danger, told.Count > 0);
        Assert.All(told, call => Assert.InRange(call.Seconds, 0.7f, 5));
        Assert.All(told.Zip(told.Skip(1)), pair => Assert.True(pair.Second.At > pair.First.At + 0.2));
    }

    [Fact]
    public void The_sound_is_on_from_the_start_and_has_its_own_volume()
    {
        var settings = new OverlaySettings();
        Assert.Equal((true, 0.6f), (AlertsOverlay.HasSound(settings), AlertsOverlay.VolumeOf(settings)));
        settings.Options["volume"] = "25";
        settings.Options["sound"] = "off";
        Assert.Equal((false, 0.25f), (AlertsOverlay.HasSound(settings), AlertsOverlay.VolumeOf(settings)));
    }
}
