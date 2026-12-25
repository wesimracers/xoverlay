using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

public sealed class ScoutTests
{
    private const int Parts = FieldScout.Parts;
    private const string Now = "2026.12.16.02";
    private static readonly DemoScript Race = DemoScript.Dry with { Field = [(DemoScript.Gtp, 12), (DemoScript.Lmp2, 10), (DemoScript.Gt3, 12)], Seed = 5 };
    private static readonly DemoScript Few = DemoScript.Dry with { Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 5)], Player = 4 };

    /// <summary>A race on its way: the state sees every frame, <paramref name="spoil"/> may change it before.</summary>
    private static RaceState Play(DemoScript script, double until, double step = 0.5, Action<RaceState, RaceSimulator, Frame>? each = null, Action<RaceSimulator, Frame>? spoil = null,
        IKnowledge? knowledge = null, string build = Now, string track = "demo-park")
    {
        var race = new RaceState(knowledge ?? NoKnowledge.Instance);
        var simulator = new RaceSimulator(script);
        var info = simulator.Info with { GameBuild = build, Track = simulator.Info.Track with { Key = track } };
        simulator.RunUntil(until, step, new Frame(), frame =>
        {
            spoil?.Invoke(simulator, frame);
            race.Update(frame, info);
            each?.Invoke(race, simulator, frame);
        });
        return race;
    }

    private static Plant Slow(float from, float until, float place, float strength = 0.10f, float length = 0.075f, int car = -1) =>
        new(PlantKind.SlowPlace, from, until, car, place, length, strength);

    // ---- times ----

    /// <summary>iRacing measures cars in every frame, the others five times per second. Our old recordings have two readings per second.</summary>
    [Theory]
    [InlineData(Sim.IRacing, 1 / 60.0)]
    [InlineData(Sim.IRacing, 0.5)]
    [InlineData(Sim.LeMansUltimate, 1 / 60.0)]
    [InlineData(Sim.RFactor2, 0.1)]
    public void Every_part_takes_as_long_as_it_really_took(Sim sim, double step)
    {
        var script = Few with { Sim = sim };
        // The truth from a second race with the same script, looked at fifty times per second.
        var (truth, before) = (new Dictionary<(int Car, int Border), double>(), new double[8]);
        var exact = new RaceSimulator(script);
        exact.RunUntil(220, 0.02, new Frame(), _ =>
        {
            for (var car = 0; car < exact.CarCount; car++)
            {
                var (from, to) = (before[car] * Parts, exact.Distance(car) * Parts);
                for (var border = (int)Math.Floor(from) + 1; border <= to; border++) truth[(car, border)] = exact.Time - (0.02 * (to - border) / (to - from));
                before[car] = exact.Distance(car);
            }
        });
        var (checkedTimes, worst) = (0, 0.0);
        Play(script, 210, step, (race, simulator, _) =>
        {
            for (var car = 0; car < simulator.CarCount; car++)
            {
                var border = (int)Math.Floor(simulator.Distance(car) * Parts);
                var part = (border + Parts - 1) % Parts;
                if (simulator.Time < 100 || !truth.TryGetValue((car, border), out var end) || !(Math.Abs(race.Field.PassedAt(car, part) - end) <= 1)) continue;
                worst = Math.Max(worst, Math.Abs(race.Field.Time(car, part) - (end - truth[(car, border - 1)])));
                checkedTimes++;
            }
        });
        Assert.True(checkedTimes > 500);
        Assert.True(worst < (step > 0.1 ? 0.06 : 0.03), $"wrong by up to {worst:F3} s");
    }

    [Fact]
    public void Pits_an_off_track_a_yellow_and_a_standstill_leave_no_time()
    {
        var script = Few with { Plants = [new(PlantKind.OffTrack, 300, 420, 1, 0.41f, Strength: 1)], FuelAtStart = 0.2f };
        var (pits, off, yellow, stood) = (0, 0, 0, 0);
        Play(script, 1000, 0.1, (race, simulator, frame) =>
        {
            foreach (ref readonly var pass in race.Field.Finished)
            {
                var time = race.Field.Time(pass.Car, pass.Part);
                if (frame.SessionTime is > 500 and < 540) { yellow++; Assert.True(float.IsNaN(time)); }
                else if (pass.Car == 1 && pass.Part == 16 && frame.SessionTime is > 300 and < 420) { off++; Assert.True(float.IsNaN(time)); }
                else if (pass.Car == 2 && pass.Until - pass.From > 20 && frame.SessionTime is > 700 and < 760) { stood++; Assert.True(float.IsNaN(time)); }
                else if (frame.Cars[pass.Car].OnPitRoad) { pits++; Assert.True(float.IsNaN(time)); }
                Assert.Equal(float.IsNaN(time), double.IsNaN(race.Field.PassedAt(pass.Car, pass.Part)));
            }
        }, Hold(car: 2, at: 700, seconds: 30, (_, frame) =>
        {
            if (frame.SessionTime is > 500 and < 540) frame.Flags = TrackFlags.Caution;
        }));
        Assert.True(pits > 10 && off > 0 && yellow > 50 && stood == 1, $"pits {pits}, off {off}, yellow {yellow}, stood {stood}");
    }

    /// <summary>A car that stands still on the track for a while and then goes on.</summary>
    private static Action<RaceSimulator, Frame> Hold(int car, double at, double seconds, Action<RaceSimulator, Frame>? more = null)
    {
        var (late, stopped) = (new List<CarSample>(), CarSample.Unknown);
        return (_, frame) =>
        {
            more?.Invoke(_, frame);
            ref var sample = ref frame.Cars[car];
            if (frame.SessionTime < at) return;
            if (late.Count == 0) stopped = sample;
            late.Add(sample);
            // Everything the car does from now on happens later.
            var shown = frame.SessionTime < at + seconds ? stopped : late[late.FindIndex(one => one.SeenAt >= frame.SessionTime - seconds)];
            sample = shown with { SeenAt = frame.SessionTime, Speed = frame.SessionTime < at + seconds ? 0 : shown.Speed };
        };
    }

    [Fact]
    public void The_dry_reference_is_the_cars_own_best_clean_lap()
    {
        var race = Play(Few with { Plants = [Slow(700, 9999, 0.5f, 0.3f)] }, 900, 0.1);
        for (var car = 0; car < 8; car++)
        {
            var lap = 0f;
            for (var part = 0; part < Parts; part++)
            {
                Assert.Equal(Trust.Measured, race.Field.DryTime(car, part).Trust);
                lap += race.Field.DryTime(car, part).Value;
            }
            Assert.InRange(lap, race.Curves.CellTimes(car).ToArray().Sum() * 0.90f, race.Curves.CellTimes(car).ToArray().Sum());
            Assert.True(race.Field.Time(car, 21) > race.Field.DryTime(car, 21).Value * 1.2f);
        }
    }

    /// <summary>The track is nearly dry, but two drivers stay on wets and lose ten seconds a lap. Measured against themselves they would lose nothing.</summary>
    [Fact]
    public void A_lap_on_wet_tyres_is_no_dry_reference_however_dry_the_track_is()
    {
        Plant[] stubborn = [new(PlantKind.ChangesTyres, 0, 9999, 4, Strength: 1), new(PlantKind.ChangesTyres, 0, 9999, 5, Strength: 1)];
        var race = Play(Few with { Weather = [new(0, 5, 0.3f), new(300, 2, 0)], Plants = stubborn }, 1000);
        float Lap(int car, Trust trust) => Enumerable.Range(0, Parts).Sum(part => race.Field.DryTime(car, part) is var time && time.Trust == trust ? time.Value : float.NaN);
        var dry = Lap(6, Trust.Measured);
        Assert.InRange(Lap(4, Trust.Estimated), dry * 0.98f, dry * 1.02f);
        Assert.InRange(Lap(5, Trust.Estimated), dry * 0.98f, dry * 1.02f);
        Assert.True(Enumerable.Range(0, Parts).Sum(part => race.Field.Time(5, part)) > dry * 1.08f);
    }

    [Fact]
    public void In_the_rain_the_reference_is_the_normal_lap_of_the_class_from_last_time_and_else_what_the_game_says()
    {
        var shelf = new Shelf();
        Play(Few, 700, knowledge: shelf).Keep();
        var wet = Few with { Weather = [new(0, 5, 0.4f)] };
        float Lap(RaceState race, int car) => Enumerable.Range(0, Parts).Sum(part => race.Field.DryTime(car, part) is { Trust: Trust.Estimated } time ? time.Value : float.NaN);
        var gt3 = new RaceSimulator(Few).LapTime(5);
        Assert.Equal(gt3, Lap(Play(wet, 400, knowledge: shelf), 5), gt3 * 0.02f);
        Assert.Equal(DemoTrack.Default.LapTimeOf(DemoScript.Gt3), Lap(Play(wet, 400), 5), 0.5f);
        Assert.True(float.IsNaN(Lap(Play(wet with { Sim = Sim.LeMansUltimate }, 400), 5)));     // LMU has no reference lap
        // Three GTPs in the first race: one more and the middle one is another car. Another class has nothing.
        Assert.True(float.IsNaN(Lap(Play(wet with { Sim = Sim.LeMansUltimate, Field = [(DemoScript.Lmp2, 5)], Player = 0 }, 400, knowledge: shelf), 1)));
    }

    // ---- slippery ----

    [Theory]
    [InlineData(Sim.IRacing, 0.5)]
    [InlineData(Sim.LeMansUltimate, 0.2)]
    [InlineData(Sim.RFactor2, 0.25)]
    public void A_stretch_that_gets_slower_for_everybody_is_found_in_time_and_is_over_when_they_are_normal_again(Sim sim, double step)
    {
        // Three rain showers at three places, one of them across the line.
        (float At, float Place)[] showers = [(800, 0.35f), (970, 0.95f), (1140, 0.625f)];
        var (found, gone, overTheLine) = (new double[3], new double[3], false);
        Play(Race with { Sim = sim, FuelAtStart = 1.5f, Plants = [.. showers.Select(shower => Slow(shower.At, shower.At + 90, shower.Place))] }, 1310, step, (race, simulator, _) =>
        {
            var now = Array.FindLastIndex(showers, shower => simulator.Time >= shower.At);
            if (now < 0)
            {
                Assert.True(race.Field.Slippery.IsEmpty, "nothing is slippery yet");
                return;
            }
            foreach (var stretch in race.Field.Slippery)
            {
                // Its parts can end one by one, but it never reaches beyond the shower.
                var (from, to) = (stretch.From - showers[now].Place, stretch.To - showers[now].Place);
                overTheLine |= to < from;
                Assert.InRange(from < -0.5f ? from + 1 : from, -0.001f, 0.051f);
                Assert.InRange(to < -0.5f ? to + 1 : to, 0.024f, 0.076f);
                if (found[now] > 0) continue;
                found[now] = simulator.Time - showers[now].At;
                Assert.True(stretch.Cars >= 4, $"rests on {stretch.Cars} cars");
                Assert.InRange(stretch.Slower, 0.05f, 0.13f);
                Assert.Equal(race.Now, stretch.Since, 0.01);
            }
            if (found[now] > 0 && gone[now] == 0 && race.Field.Slippery.IsEmpty) gone[now] = simulator.Time - showers[now].At - 90;
        });
        Assert.All(found, seconds => Assert.InRange(seconds, 5, 45));
        Assert.All(gone, seconds => Assert.InRange(seconds, 5, 70));
        Assert.True(overTheLine);
    }

    private static float Apart(float one, float other) => MathF.Abs(one - other - MathF.Round(one - other));

    /// <summary>In a small field nobody comes by for a while, and now and then a car is missing. That is neither an end nor news. And in a large one the last slow cars are no news after the first normal ones.</summary>
    [Theory]
    [InlineData(3, 0.6f, 6, 16)]
    [InlineData(5, 0.6f, 6, 16)]
    [InlineData(4, 0.15f, 6, 14)]
    [InlineData(5, 0.6f, 24, 40)]
    public void One_shower_is_one_piece_of_news(int seed, float place, int gtp, int gt3)
    {
        var (begun, was, since) = (0, false, new HashSet<double>());
        var script = Race with { Field = [(DemoScript.Gtp, gtp), (DemoScript.Gt3, gt3)], Player = 10, Seed = seed, Plants = [Slow(750, 960, place)] };
        Play(script, 1080, each: (race, _, _) =>
        {
            foreach (var stretch in race.Field.Slippery)
            {
                since.Add(stretch.Since);
                Assert.True(stretch is { Cars: > 0, Slower: > 0.02f and < 0.12f }, stretch.ToString());
            }
            if (!race.Field.Slippery.IsEmpty && !was) begun++;
            was = !race.Field.Slippery.IsEmpty;
        }, spoil: (_, frame) =>
        {
            if (frame.SessionTime > 850) frame.Cars[3] = CarSample.Unknown;
        });
        Assert.Equal((1, 1, false), (begun, since.Count, was));
    }

    [Fact]
    public void A_full_course_yellow_ends_it_at_once_and_for_good()
    {
        var before = false;
        Play(Race with { Plants = [Slow(560, 630, 0.4f, 0.2f)] }, 760, each: (race, _, frame) =>
        {
            if (frame.SessionTime < 620) before |= !race.Field.Slippery.IsEmpty;
            else Assert.True(race.Field.Slippery.IsEmpty && (frame.SessionTime > 700 || float.IsNaN(race.Field.Slow(17))));
        }, spoil: (_, frame) => frame.Flags |= frame.SessionTime is >= 620 and < 700 ? TrackFlags.Caution : 0);
        Assert.True(before);
    }

    /// <summary>A car stands there for minutes. When it is gone, nobody knows any more how slippery the place is.</summary>
    [Fact]
    public void A_place_that_nobody_could_judge_for_two_minutes_is_forgotten()
    {
        var before = false;
        Play(Race with { Plants = [Slow(560, 640, 0.4f, 0.2f)] }, 790, each: (race, _, frame) =>
        {
            if (frame.SessionTime < 620) before |= !race.Field.Slippery.IsEmpty;
            else if (frame.SessionTime > 623) Assert.True(race.Field.Slippery.IsEmpty);
        }, spoil: (_, frame) =>
        {
            for (var car = 20; car < 23 && frame.SessionTime is > 620 and < 770; car++) frame.Cars[car] = frame.Cars[car] with { Spot = TrackSpot.OffTrack, LapFraction = 0.41f + ((car - 20) * 0.025f), Speed = 0 };
        });
        Assert.True(before);
    }

    [Fact]
    public void A_dry_race_has_no_slippery_stretch() => Play(DemoScript.Dry, 3700, each: (race, _, _) => Assert.True(race.Field.Slippery.IsEmpty));

    [Fact]
    public void Rain_on_the_whole_track_and_the_change_to_wet_tyres_are_no_slippery_stretch() =>
        Play(DemoScript.RainBegins with { Weather = [new(0, 1, 0), new(700, 3, 0.2f), new(800, 4, 0.4f), new(1000, 5, 0.5f)] }, 1500,
            each: (race, _, _) => Assert.True(race.Field.Slippery.IsEmpty));

    [Fact]
    public void One_slow_part_is_no_slippery_stretch_when_the_next_one_is_only_a_little_slower()
    {
        var (slow, next) = (0f, 0f);
        Play(Race with { Plants = [Slow(560, 9999, 0.4f, 0.2f, length: 0.025f), Slow(560, 9999, 0.425f, 0.037f, length: 0.025f)] }, 700, each: (race, _, _) =>
        {
            Assert.True(race.Field.Slippery.IsEmpty);
            (slow, next) = (float.MaxNumber(slow, race.Field.Slow(16)), float.MaxNumber(next, race.Field.Slow(17)));
        });
        Assert.InRange(slow, 0.15f, 0.25f);
        Assert.InRange(next, 0.03f, 0.05f);
    }

    /// <summary>
    /// Cars with laps of exactly 100 s, so many seconds behind the first one, measured exactly on the borders of the parts or a
    /// hair before them. On their sixth lap the slow ones need a fifth longer for two parts.
    /// </summary>
    private static List<SlipperyStretch> Follow(IEnumerable<double> behind, Func<int, bool> isSlow, bool hairBefore = false)
    {
        var (found, driven) = (new List<SlipperyStretch>(), behind.Select(seconds => 1 - (seconds / 100)).ToArray());
        Play(Race, 660, 0.1, (race, _, _) => found.AddRange(race.Field.Slippery), (_, frame) =>
        {
            Array.Fill(frame.Cars, CarSample.Unknown, driven.Length, frame.CarCount - driven.Length);
            for (var car = 0; car < driven.Length; car++)
            {
                driven[car] += driven[car] is > 6.4 and < 6.45 && isSlow(car) ? 0.001 / 1.2 : 0.001;
                var place = (float)(driven[car] % 1);
                if (hairBefore && place > 0) place = MathF.BitDecrement(place);
                frame.Cars[car] = frame.Cars[car] with { LapFraction = place, LapsCompleted = (int)driven[car], Spot = TrackSpot.OnTrack, OnPitRoad = false, Speed = 50 };
            }
        });
        return found;
    }

    [Theory]
    [InlineData(3, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public void The_first_cars_of_four_trains_must_have_been_slow(int trains, bool slippery, bool hairBefore)
    {
        // Eleven trains of two cars, nine seconds apart.
        var found = Follow(Enumerable.Range(0, 22).Select(car => (car / 2 * 9.0) + (car % 2)), car => car / 2 >= 4 && car / 2 < 4 + trains, hairBefore);
        Assert.Equal(slippery, found.Count > 0);
        if (slippery) Assert.Equal((0.4f, 0.45f, 4), (found[0].From, found[0].To, found[0].Cars));
    }

    [Fact]
    public void A_train_behind_one_slow_car_is_no_alarm() =>
        // Fourteen cars a second apart, all of them slow, and eight on their own that are not.
        Assert.Empty(Follow(Enumerable.Range(0, 22).Select(car => car < 14 ? car : 14 + ((car - 13) * 9.0)), car => car < 14));

    /// <summary>On other tyres a car starts anew. iRacing's number for them can jump for a moment, and that is no change of tyres.</summary>
    [Fact]
    public void A_tyre_number_that_flickers_does_not_cost_a_car_what_is_known_about_it()
    {
        var (passes, compared) = (0, 0);
        Play(Few, 900, 0.25, (race, _, frame) =>
        {
            foreach (ref readonly var pass in race.Field.Finished)
                if (pass.Car == 5 && frame.SessionTime > 500) (passes, compared) = (passes + 1, compared + (pass.Usual > 0 ? 1 : 0));
        }, (_, frame) =>
        {
            if (frame.SessionTime % 90 < 1) frame.Cars[5].Tyre = 'W';
        });
        Assert.True(passes > 100);
        Assert.Equal(passes, compared);
    }

    /// <summary>Cold tyres, a full tank: when many stop on the same laps, the corners after the pits would look slippery.</summary>
    [Fact]
    public void On_the_first_lap_out_of_the_pits_a_car_is_compared_with_nothing()
    {
        var (since, compared) = (-1, new List<int>());
        Play(Few with { FuelAtStart = 0.35f }, 1300, each: (race, _, frame) =>
        {
            if (frame.Cars[0].OnPitRoad) since = 0;
            foreach (ref readonly var pass in race.Field.Finished)
            {
                if (pass.Car != 0 || frame.Cars[0].OnPitRoad || since < 0) continue;
                since++;
                if (pass.Usual > 0) compared.Add(since);
            }
        });
        Assert.InRange(compared[0], Parts, Parts + 2);
    }

    [Fact]
    public void With_fifteen_cars_it_stays_silent()
    {
        var script = Race with { Field = [(DemoScript.Gtp, 5), (DemoScript.Lmp2, 5), (DemoScript.Gt3, 5)], Plants = [Slow(700, 9999, 0.4f, 0.2f)] };
        Play(script, 900, each: (race, _, _) =>
        {
            Assert.True(race.Field.Slippery.IsEmpty);
            Assert.True(float.IsNaN(race.Field.Slow(17)));
        });
    }

    [Fact]
    public void Where_a_car_stands_or_a_yellow_is_out_it_is_a_hazard_and_not_grip()
    {
        var script = Race with { Plants = [Slow(560, 9999, 0.4f, 0.2f)] };
        Action<RaceState, RaceSimulator, Frame> nothing = (race, _, _) => Assert.True(race.Field.Slippery.IsEmpty);
        Play(script, 660, each: nothing, spoil: (_, frame) => frame.Cars[20] = frame.Cars[20] with { Spot = TrackSpot.OffTrack, LapFraction = 0.44f, Speed = 0 });
        // The local yellow of iRacing: it is shown when the danger is close.
        Play(script, 660, each: (race, _, frame) => Assert.True((frame.Flags & TrackFlags.Yellow) == 0 || race.Field.Slippery.IsEmpty),
            spoil: (_, frame) => frame.Flags |= frame.SessionTime > 560 && frame.PlayerCar.LapFraction is > 0.25f and < 0.5f ? TrackFlags.Yellow : 0);
        Play(script, 660, each: nothing, spoil: (_, frame) => frame.Flags |= frame.SessionTime > 560 ? TrackFlags.Caution : 0);
    }

    /// <summary>LMU does that while it has not counted the lap. Nobody stands there.</summary>
    [Fact]
    public void A_car_held_at_the_line_is_no_hazard()
    {
        var found = false;
        Play(Race with { Plants = [Slow(560, 9999, 0.95f, 0.2f)] }, 660, each: (race, _, _) => found |= !race.Field.Slippery.IsEmpty,
            spoil: (_, frame) => frame.Cars[20] = frame.Cars[20] with { LapFraction = MathF.BitDecrement(1) });
        Assert.True(found);
    }

    [Fact]
    public void Qualifying_never_has_a_slippery_stretch()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(Race with { Plants = [Slow(700, 9999, 0.4f, 0.2f)] });
        var info = simulator.Info with { Sessions = [new SessionItem(0, SessionKind.Qualifying, "QUALIFY", 1200, -1)] };
        simulator.RunUntil(850, 0.5, new Frame(), frame =>
        {
            race.Update(frame, info);
            Assert.True(race.Field.Slippery.IsEmpty);
        });
        Assert.True(race.Field.Slow(17) > 0.1f);
    }

    // ---- traps ----

    private static Plant Off(float place, float chance, int car = -1, float from = 60, float until = 9999) => new(PlantKind.OffTrack, from, until, car, place, Strength: chance);

    [Fact]
    public void Two_bad_places_give_exactly_two_traps()
    {
        // Now and then somebody leaves the track elsewhere too.
        Plant[] luck = [.. Enumerable.Range(0, 10).Select(n => Off((n + 0.6f) / 10, 0.008f))];
        var race = Play(Race with { Player = 25, Plants = [Off(0.342f, 0.2f), Off(0.998f, 0.15f), .. luck] }, 1000);
        var traps = race.Field.Traps.ToArray();
        Assert.Equal(2, traps.Length);
        Assert.Single(traps, trap => Apart(trap.Fraction, 0.342f) < 0.01f);
        Assert.Single(traps, trap => Apart(trap.Fraction, 0.998f) < 0.01f);
        Assert.True(traps[0].Moments >= traps[1].Moments && traps[1].Moments >= 4);
        Assert.All(traps, trap => Assert.True(trap.Cars is >= 3 and <= 12 && !trap.Wet));
    }

    [Fact]
    public void Where_cars_leave_the_track_everywhere_only_a_far_worse_place_is_a_trap()
    {
        Plant[] everywhere = [.. Enumerable.Range(0, 20).Select(n => Off((n + 0.5f) / 20, 0.12f))];
        Assert.True(Play(Race with { Player = 25, Plants = everywhere }, 1000).Field.Traps.IsEmpty);
        var trap = Assert.Single(Play(Race with { Player = 25, Plants = [.. everywhere, Off(0.4f, 0.8f)] }, 1000).Field.Traps.ToArray());
        Assert.InRange(trap.Fraction, 0.4f, 0.41f);
    }

    [Fact]
    public void Drivers_who_cut_a_corner_on_every_lap_neither_make_a_trap_nor_hide_one()
    {
        // Eight GT3 drivers cut a corner on every lap, always two of them the same one. Four others lose the car once, all at the same place.
        Plant[] habits = [.. Enumerable.Range(0, 8).Select(n => Off(0.45f + (n / 2 * 0.1f), 1, car: 22 + n))];
        Plant[] slips = [.. Enumerable.Range(0, 4).Select(n => Off(0.3f, 1, car: 30 + n, from: 300, until: 412))];
        var race = Play(Race with { Player = 25, Plants = [.. habits, .. slips] }, 1000);
        var trap = Assert.Single(race.Field.Traps.ToArray());
        Assert.Equal(4, trap.Cars);
        Assert.InRange(trap.Fraction, 0.3f, 0.31f);
    }

    /// <summary>Alone on the track, evening after evening, always off in the same corner: that says something about him, but it does not "catch many".</summary>
    [Fact]
    public void One_driver_alone_makes_no_trap_however_often_he_comes_back()
    {
        var shelf = new Shelf();
        for (var evening = 0; evening < 4; evening++)
        {
            var race = Play(Few with { Field = [(DemoScript.Gt3, 1)], Player = 0, Plants = [Off(0.4f, 1)], Seed = evening }, 420, knowledge: shelf);
            Assert.True(race.Field.Traps.IsEmpty);
            race.Keep();
        }
    }

    [Fact]
    public void Leaving_the_track_twice_within_eight_seconds_is_one_moment()
    {
        var race = Play(Few with { Plants = [Off(0.40f, 1, until: 700), Off(0.44f, 1, until: 700)] }, 700);
        Assert.InRange(Assert.Single(race.Field.Traps.ToArray()).Fraction, 0.4f, 0.41f);
    }

    [Fact]
    public void Traps_are_learned_over_sessions_for_each_class_and_for_wet_or_dry()
    {
        var shelf = new Shelf();
        var dry = Race with { Player = 25, Plants = [Off(0.7f, 0.3f)] };
        var once = Play(dry, 500, knowledge: shelf);
        once.Keep();
        once.Keep();        // the game closed, then the app: nothing counts twice
        var first = Assert.Single(once.Field.Traps.ToArray());
        TrapPlace[] Early(DemoScript script, string build = Now, string track = "demo-park") =>
            Play(script with { Plants = [] }, 70, knowledge: shelf, build: build, track: track).Field.Traps.ToArray();
        Assert.Equal(first with { Fraction = Early(dry)[0].Fraction }, Assert.Single(Early(dry)));
        Assert.Empty(Early(dry with { Weather = [new(0, 5, 0.3f)] }));
        Assert.NotEmpty(Early(dry with { Player = 2 }));                                        // the prototypes had their own moments there
        Assert.Empty(Early(dry, track: "elsewhere"));
        Assert.NotEmpty(Early(dry, "2027.02.03.01"));                                           // the same season
        Assert.Empty(Early(dry, "2027.03.09.01"));
        // In the next race everybody is somebody else, only the driver is not, and both together make the place worse.
        var (alone, both) = (Play(dry with { Seed = 77 }, 500).Field.Traps[0], Play(dry with { Seed = 77 }, 500, knowledge: shelf).Field.Traps[0]);
        Assert.Equal(first.Moments + alone.Moments, both.Moments);
        Assert.InRange(both.Cars, first.Cars + alone.Cars - 1, first.Cars + alone.Cars);
    }

    /// <summary>The new start plays the recording of the same race again. LMU gives a race no name by which it could be known.</summary>
    [Fact]
    public void An_app_that_starts_again_in_the_middle_of_a_race_learns_nothing_twice()
    {
        var (calm, restless) = (new Shelf(), new Shelf());
        var script = Race with { Player = 25, Plants = [Off(0.7f, 0.3f)], Sim = Sim.LeMansUltimate };
        foreach (var shelf in new[] { calm, restless }) Play(script with { Seed = 78 }, 400, knowledge: shelf).Keep();
        foreach (var until in new[] { 300, 400 }) Play(script, until, knowledge: restless).Keep();
        var expected = Play(script, 500, knowledge: calm).Field.Traps.ToArray();
        Assert.Equal(expected, Play(script, 500, knowledge: restless).Field.Traps.ToArray());
        // Another race is another race.
        Assert.True(Play(script with { Seed = 79 }, 500, knowledge: restless).Field.Traps[0].Moments > expected[0].Moments);
    }

    [Fact]
    public void Places_from_before_the_new_rule_for_off_tracks_are_forgotten()
    {
        var shelf = new Shelf();
        var script = Race with { Player = 25, Plants = [Off(0.7f, 0.3f)] };
        var before = Play(script, 500, knowledge: shelf, build: "2026.12.08.01");
        before.Keep();
        Assert.Single(before.Field.Traps.ToArray());
        Assert.Empty(Play(script with { Plants = [] }, 70, knowledge: shelf).Field.Traps.ToArray());
    }

    [Theory]
    [InlineData(Sim.IRacing, "2026.12.16.02", "2027.01.12.01", false)]
    [InlineData(Sim.IRacing, "2026.12.16.02", "2027.03.09.01", true)]
    [InlineData(Sim.IRacing, "2026.11.03.01", "2026.12.16.02", true)]
    [InlineData(Sim.LeMansUltimate, "1.5.0.2", "1.5.1", false)]
    [InlineData(Sim.LeMansUltimate, "1.5.0.2", "1.6.0.1", true)]
    [InlineData(Sim.RFactor2, "", "", false)]
    [InlineData(Sim.IRacing, "", "2026.12.16.02", true)]
    [InlineData(Sim.IRacing, "what is this", "nobody.knows", false)]
    public void Learned_numbers_hold_until_the_next_big_update(Sim sim, string learned, string now, bool startAgain) => Assert.Equal(startAgain, GameUpdate.Between(sim, learned, now));

    // ---- everything that goes wrong ----

    /// <summary>Cars vanish, are towed to the pits, change their driver, hang in the air and jump, and the clock hiccups.</summary>
    [Theory]
    [InlineData(Sim.IRacing, 0.1)]
    [InlineData(Sim.LeMansUltimate, 0.1)]
    public void Cars_that_vanish_are_towed_or_hang_do_no_harm(Sim sim, double step)
    {
        var random = new Random(4);
        var (trouble, until) = (new int[34], new double[34]);
        var held = new CarSample[34];
        var worst = 0f;
        Play(Race with { Sim = sim, FuelAtStart = 1.5f }, 650, step, (race, simulator, frame) =>
        {
            Assert.True(race.Field.Slippery.IsEmpty && race.Field.Traps.IsEmpty);
            foreach (ref readonly var pass in race.Field.Finished)
                if (pass.Clean && pass.Usual > 0) worst = Math.Max(worst, MathF.Abs(race.Field.Time(pass.Car, pass.Part) / pass.Usual - 1));
        }, (_, frame) =>
        {
            for (var car = 0; car < 34; car++)
            {
                ref var sample = ref frame.Cars[car];
                if (frame.SessionTime > until[car])
                {
                    trouble[car] = 0;
                    if (random.NextDouble() < 0.001) (trouble[car], until[car], held[car]) = (random.Next(1, 4), frame.SessionTime + (random.NextDouble() * 15), sample);
                }
                sample = trouble[car] switch
                {
                    1 => CarSample.Unknown,
                    2 => sample with { LapFraction = 0.001f, Spot = TrackSpot.PitStall, OnPitRoad = true },
                    3 => held[car] with { SeenAt = sim == Sim.IRacing ? sample.SeenAt : held[car].SeenAt },
                    _ => sample,
                };
            }
        });
        Assert.True(worst < 0.25f, $"a clean pass was {worst:P0} off");
    }

    [Fact]
    public void A_car_that_blinks_for_a_second_keeps_its_times()
    {
        var (whole, blinking) = (Play(Few, 300, 0.1), Play(Few, 300, 0.1, spoil: (_, frame) =>
        {
            for (var car = 0; car < frame.CarCount; car++)
                if ((frame.SessionTime + car) % 10 < 1) frame.Cars[car] = CarSample.Unknown;
        }));
        for (var car = 0; car < 8; car++)
            for (var part = 0; part < Parts; part++) Assert.Equal(whole.Field.Time(car, part), blinking.Field.Time(car, part), 0.3f);
    }

    [Fact]
    public void Somebody_else_in_the_same_car_index_starts_with_nothing()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(Few);
        var frame = new Frame();
        simulator.RunUntil(500, 0.5, frame, f => race.Update(f, simulator.Info));
        Assert.True(race.Field.Time(3, 10) > 0 && race.Field.DryTime(3, 10).Trust == Trust.Measured);
        var drivers = simulator.Info.Drivers.ToArray();
        drivers[3] = drivers[3]! with { EntryId = 999 };
        drivers[4] = drivers[4]! with { Name = "Second driver of the same team" };
        race.Update(frame, simulator.Info with { Version = 2, Drivers = drivers });
        Assert.True(float.IsNaN(race.Field.Time(3, 10)) && race.Field.DryTime(3, 10).Trust == Trust.Estimated);
        Assert.True(race.Field.Time(4, 10) > 0 && race.Field.DryTime(4, 10).Trust == Trust.Measured);
    }

    [Fact]
    public void Ordinary_frames_and_questions_cost_no_memory()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Busy with { PassCost = [0.2f] });
        simulator.RunUntil(700, 0.5, new Frame(), frame => race.Update(frame, simulator.Info));
        for (var pair = 0; pair < 9; pair++) race.Prices.Cheapest(1 + (pair / 3), 1 + (pair % 3));      // every pair of classes has met by now
        var passes = race.Prices.Known;
        Garbage.AssertNone(() =>
        {
            var frames = Enumerable.Range(0, 200).Select(_ =>
            {
                var frame = new Frame();
                simulator.Step(1 / 60.0, frame);
                return frame;
            }).ToArray();
            race.Update(frames[0], simulator.Info);
            return Garbage.Of(() =>
            {
                foreach (var frame in frames.AsSpan(1))
                {
                    race.Update(frame, simulator.Info);
                    for (var part = 0; part < Parts; part++) _ = race.Field.Slow(part) + race.Field.DryTime(5, part).Value + race.Prices.Price(3, 1, part / (float)Parts).Value;
                }
            });
        });
        Assert.True(race.Prices.Known > passes);
    }

    /// <summary>Knowledge in memory, through the same texts as on the disk.</summary>
    internal sealed class Shelf : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, string> _documents = [];

        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _documents.TryGetValue(key, out var text) ? JsonSerializer.Deserialize(text, type) : null;

        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => _documents[key] = JsonSerializer.Serialize(document, type);
    }
}
