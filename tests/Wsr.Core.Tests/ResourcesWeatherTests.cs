using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class ResourcesWeatherTests
{
    private const int Me = 1;

    /// <summary>Laps of about 35 seconds. Wet at first; dry tyres are faster from 420 s on, the rest of the field only comes in at 900 s.</summary>
    private static readonly DemoScript Drying = new()
    {
        Track = SmallTracks.SmallPark(2200),
        Field = [(DemoScript.Gtp, 5), (DemoScript.Gt3, 5)], Formation = 10, RaceSeconds = 1000, Player = Me, Seed = 31,
        Weather = [new(0, 5, 0.3f), new(200, 4, 0.1f), new(420, 3, 0), new(900, 2, 0)],
    };

    /// <summary>Dry at first; wets are faster from 520 s on.</summary>
    private static readonly DemoScript Rain = Drying with { Weather = [new(0, 1, 0), new(360, 2, 0.1f), new(430, 3, 0.2f), new(520, 4, 0.4f), new(700, 5, 0.5f)] };

    private static Plant Changes(int car, float at, TyreKind to) => new(PlantKind.ChangesTyres, at, 5000, car, Strength: to == TyreKind.Wet ? 1 : 0);

    private readonly record struct Word(double At, Crossover Crossover, TyreKind Own);

    /// <summary>Plays a script and notes every change of the answer.</summary>
    private static List<Word> Play(DemoScript script, double until, IKnowledge? knowledge = null, Action<RaceState, RaceSimulator>? look = null)
    {
        var race = new RaceState(knowledge ?? NoKnowledge.Instance);
        var simulator = new RaceSimulator(script);
        var words = new List<Word>();
        simulator.RunUntil(until, 0.1, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            look?.Invoke(race, simulator);
            var now = race.Weather.Crossover;
            if (words.Count == 0 || (words[^1].Crossover.Better, words[^1].Crossover.Active, words[^1].Crossover.Trust) != (now.Better, now.Active, now.Trust)) words.Add(new Word(simulator.Time, now, race.Tyres.Kind(Me)));
        });
        race.End();
        return words;
    }

    [Theory]
    [InlineData(31, Sim.IRacing)]
    [InlineData(32, Sim.IRacing)]
    [InlineData(33, Sim.IRacing)]
    [InlineData(31, Sim.LeMansUltimate)]      // it has no reference laps, and nobody has driven a dry one yet
    [InlineData(32, Sim.RFactor2)]
    public void Two_early_birds_on_dry_tyres_show_the_moment_and_never_too_early(int seed, Sim sim)
    {
        var (last, lap) = (default(Crossover), 0f);
        var words = Play(Drying with { Seed = seed, Sim = sim, Plants = [Changes(3, 200, TyreKind.Dry), Changes(7, 230, TyreKind.Dry)] }, 640, look: (race, simulator) => (last, lap) = (race.Weather.Crossover, simulator.LapTime(Me)));
        var call = words.First(word => word.Crossover.Better == TyreKind.Dry);
        Assert.InRange(call.At, 420, 490);      // within two laps
        Assert.Equal(TyreKind.Wet, call.Own);
        Assert.Equal((2, true), (call.Crossover.Cars, call.Crossover.Active));
        // Two laps each make it a fact. Later the seconds are right too: 12% slower than dry against 5%.
        var proven = words.First(word => word.Crossover is { Better: TyreKind.Dry, Trust: Trust.Measured });
        Assert.InRange(proven.At, 420, 490);
        Assert.True(proven.Crossover.GainTrend > 0);
        Assert.Equal(lap * (1 - (1.05 / 1.12)), last.Gain, 0.5);
        Assert.DoesNotContain(words, word => word.At > call.At && word.Crossover.Better != TyreKind.Dry);
        // Before that they say the truth too: still slower.
        Assert.Contains(words, word => word.At < 420 && word.Crossover is { Better: TyreKind.Wet, Gain: < 0 });
    }

    /// <summary>"I could see who is faster on wet or dry": by sector, and for each car that has changed.</summary>
    [Fact]
    public void Each_part_of_the_lap_and_each_car_says_what_the_other_tyres_bring()
    {
        var (seen, whole) = (0, 0);
        Play(Drying with { Plants = [Changes(3, 200, TyreKind.Dry), Changes(7, 230, TyreKind.Dry), Changes(8, 260, TyreKind.Dry)] }, 640, look: (race, _) =>
        {
            if (race.Frame.SessionTime < 560 || race.Weather.Crossover is not { Trust: Trust.Measured } now) return;
            TyreSplit[] parts = [race.Weather.OtherTyresIn(0, 0.3f), race.Weather.OtherTyresIn(0.3f, 0.7f), race.Weather.OtherTyresIn(0.7f, 1)];
            whole++;
            if (parts.Any(static part => float.IsNaN(part.Gain))) return;
            seen++;
            Assert.All(parts, static part => Assert.InRange(part.OnOther, 2, 3));
            // Together they are the whole lap.
            Assert.Equal(now.Gain, parts.Sum(static part => part.Gain), 0.8);
            foreach (var car in (int[])[3, 7, 8])
                if (race.Weather.TyresBring(car) is var bring && !float.IsNaN(bring)) Assert.Equal(now.Gain, bring, 1.2);
            // Whoever stays on wets loses as much.
            Assert.True(!(race.Weather.TyresBring(Me) > 0));
        });
        Assert.True(whole > 100 && seen > whole / 2, $"{seen} of {whole}");
    }

    [Fact]
    public void One_car_alone_is_no_proof_in_its_first_lap()
    {
        var first = double.NaN;
        var words = Play(Drying with { Plants = [Changes(3, 430, TyreKind.Dry)] }, 640, look: (race, _) =>
        {
            if (double.IsNaN(first) && race.Tyres.Kind(3) == TyreKind.Dry) first = race.Frame.SessionTime;
        });
        var call = words.First(word => word.Crossover.Better == TyreKind.Dry);
        Assert.InRange(call.At - first, 50, 120);
        Assert.Equal((1, Trust.Estimated), (call.Crossover.Cars, call.Crossover.Trust));
    }

    [Fact]
    public void One_car_that_lies_about_its_tyres_changes_nothing()
    {
        var words = Play(Drying with { Plants = [new(PlantKind.ShowsWrongTyre, 0, 5000, 3)] }, 640);
        Assert.DoesNotContain(words, word => word.Crossover.Better == TyreKind.Dry);
    }

    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    public void In_the_rain_the_first_cars_on_wets_show_the_moment(int seed)
    {
        var words = Play(Rain with { Seed = seed, Plants = [Changes(3, 370, TyreKind.Wet), Changes(7, 400, TyreKind.Wet)] }, 640);
        var call = words.First(word => word.Crossover.Better == TyreKind.Wet);
        Assert.InRange(call.At, 520, 590);
        Assert.Equal(TyreKind.Dry, call.Own);
        Assert.True(call.Crossover is { Active: true, Cars: >= 2, Gain: > 0 });
    }

    [Fact]
    public void In_the_rain_it_is_also_seen_when_nobody_has_tried_wets()
    {
        var words = Play(Rain, 620);
        var call = words.First(word => word.Crossover.Better == TyreKind.Wet);
        Assert.InRange(call.At, 520, 590);
        Assert.Equal((0, 0, Trust.Estimated), (call.Crossover.Cars, call.Crossover.Laps, call.Crossover.Trust));
    }

    /// <summary>
    /// One car on wets proves nothing, and when all the others change on the same lap nobody can tell for a while. That is no reason to take the word back:
    /// he was called in, told to stay out half a minute later, and called in once more a lap after that.
    /// </summary>
    [Theory]
    [InlineData(31, 480)]
    [InlineData(32, 480)]
    [InlineData(33, 500)]
    public void The_word_for_wets_is_not_taken_back_while_the_others_change(int seed, float first)
    {
        var words = Play(Rain with { Seed = seed, Plants = [Changes(3, first, TyreKind.Wet)] }, 700);
        var call = words.First(word => word.Crossover.Better == TyreKind.Wet);
        Assert.InRange(call.At, 520, 590);
        Assert.DoesNotContain(words, word => word.At > call.At && word.Own == TyreKind.Dry && word.Crossover.Better != TyreKind.Wet);
    }

    /// <summary>
    /// LMU and rFactor 2 show the new tyres while the car still stands in its box, and its stop is in the book a second after it has left the lane. Until then all its
    /// laps on slicks and the stop itself counted as one slow lap on wets: he was called in, told to stay out half a minute later, and called in once more.
    /// </summary>
    [Theory]
    [InlineData(2, Sim.LeMansUltimate)]
    [InlineData(7, Sim.RFactor2)]
    public void Who_comes_out_on_other_tyres_is_not_judged_by_his_laps_on_the_old_ones(int seed, Sim sim)
    {
        var seen = 0;
        Play(DemoScript.RainBegins with { Seed = seed, Sim = sim, Player = Me }, 2300, look: (race, _) =>
        {
            if (race.Tyres.Kind(Me) != TyreKind.Dry || race.Weather.Crossover is not { Cars: > 0 } crossover) return;
            Assert.True(crossover.Laps <= 2 * crossover.Cars, $"at {race.Frame.SessionTime:F0} s {crossover.Cars} cars have done {crossover.Laps} laps on wets");
            seen++;
        });
        Assert.True(seen > 0);
    }

    /// <summary>In a recorded race the first one on slicks was called back in for wets on his lap out of the pits, because he was slow on it. Four laps later everybody had slicks.</summary>
    [Fact]
    public void Nobody_is_judged_by_his_first_laps_on_other_tyres()
    {
        var (since, laps) = (-1, new List<(int Laps, TyreKind Better)>());
        Play(Drying with { Plants = [Changes(Me, 200, TyreKind.Dry)] }, 420, look: (race, _) =>
        {
            if (race.Tyres.Kind(Me) != TyreKind.Dry) return;
            if (since < 0) since = race.Frame.PlayerCar.LapsCompleted;
            laps.Add((race.Frame.PlayerCar.LapsCompleted - since, race.Weather.Crossover.Better));
        });
        Assert.All(laps.Where(look => look.Laps < 2), look => Assert.Equal(TyreKind.Unknown, look.Better));
        // They are slower still, and then he may know it.
        Assert.Contains(laps, look => look.Better == TyreKind.Wet);
    }

    [Fact]
    public void Wets_that_race_control_does_not_allow_yet_are_no_advice()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(Rain);
        simulator.RunUntil(600, 0.1, new Frame(), frame =>
        {
            frame.Known |= KnownFacts.WetDeclared;
            frame.Weather.DeclaredWet = false;
            race.Update(frame, simulator.Info);
            Assert.NotEqual(TyreKind.Wet, race.Weather.Crossover.Better);
        });
    }

    [Fact]
    public void A_dry_race_never_brings_a_word()
    {
        var words = Play(Drying with { Weather = [new(0, 1, 0)] }, 700, look: (race, _) => Assert.True(race.Weather is { Raining: false, Track: TrackTrend.Steady or TrackTrend.Unknown }));
        Assert.Equal((false, TyreKind.Unknown), (Assert.Single(words).Crossover.Active, words[0].Crossover.Better));
    }

    /// <summary>
    /// As in a recorded race: a few started on slicks, and from the second lap on they were quicker than all the others. But he had compared them with each other
    /// in the crowd of the first lap, one at the line and the next still at walking pace, and said that wets were six seconds faster until everybody had changed.
    /// </summary>
    [Fact]
    public void A_few_who_started_on_slicks_are_judged_by_their_laps_and_not_by_the_crowd_of_the_first()
    {
        var stage = new LapsStage(16, at: -0.3) { Step = 0.25, Weather = Sky(4) };
        for (var car = 0; car < stage.Cars.Length; car++) (stage.Cars[car].Tyre, stage.Cars[car].Distance) = (car % 4 == 2 ? 'D' : 'W', -0.3 - (car * 0.02));
        stage.Run(12);
        stage.Phase = SessionPhase.Racing;
        stage.Run(560, () =>
        {
            for (var car = 0; car < stage.Cars.Length; car++)
                stage.Cars[car].LapTime = (stage.Cars[car].Tyre == 'D' ? 58 : 61) + (0.1 * car) + (stage.Cars[car].Distance < 0.6 ? 40 : 0);
            if (stage.Cars[0].Distance > 4.2) Assert.Equal(TyreKind.Dry, stage.Race.Weather.Crossover.Better);
        });
        Assert.InRange(stage.Race.Weather.Crossover.Gain, 2, 4);
    }

    /// <summary>In practice and qualifying everybody rolls through some laps to cool his tyres. That says nothing about wet or dry.</summary>
    [Theory]
    [InlineData(SessionKind.Practice, 0, TyreKind.Unknown)]
    [InlineData(SessionKind.Practice, 2.4, TyreKind.Dry)]
    [InlineData(SessionKind.Qualifying, -2.4, TyreKind.Wet)]
    public void Slow_laps_between_the_quick_ones_do_not_decide_in_practice(SessionKind kind, double dryFaster, TyreKind better)
    {
        const int cars = 12;
        var random = new Random(3);
        var stage = new LapsStage(cars, kind, at: 0.5, phase: SessionPhase.Racing) { Step = 0.5, Weather = Sky(3) };
        for (var car = 0; car < cars; car++) (stage.Cars[car].Distance, stage.Cars[car].Tyre) = (random.NextDouble(), car % 2 == 0 ? 'D' : 'W');
        var laps = new int[cars];
        var (right, wrong) = (0, 0);
        stage.Run(1500, () =>
        {
            for (var car = 0; car < cars; car++)
            {
                if ((int)stage.Cars[car].Distance == laps[car]) continue;
                laps[car]++;
                stage.Cars[car].LapTime = random.Next(2) == 0 ? 60 + random.NextDouble() - (car % 2 == 0 ? dryFaster : 0) : 70 + (6 * random.NextDouble());
            }
            var crossover = stage.Race.Weather.Crossover;
            Assert.NotEqual(Trust.Measured, crossover.Trust);
            if (stage.Time < 600) return;
            if (crossover.Better == better) right++;
            else wrong++;
        });
        Assert.True(right > 9 * wrong, $"{right} looks right, {wrong} wrong");
    }

    [Fact]
    public void What_wets_cost_is_remembered_for_the_class_here_and_everywhere()
    {
        var notes = new KeptKnowledge();
        Play(Drying with { Weather = [new(0, 5, 0.3f), new(200, 4, 0), new(420, 2, 0), new(500, 1, 0)] }, 1000, notes);
        Assert.Equal(["", "", "demo-park", "demo-park"], notes.Texts.Keys.Where(key => key.Topic == "wet-tyres").Select(key => key.Track).Order());
        foreach (var name in new[] { "GTP", "GT3" })
        {
            var note = notes.Load(new KnowledgeKey("wet-tyres", Sim.IRacing, "demo-park", name), ResourceJson.Default.WetNote)!;
            Assert.Equal(1.13, note.Pace, 0.02);        // 12.5 to 13% in the simulator, against the best lap a little more
        }
    }

    [Fact]
    public void A_corner_that_stays_wet_is_found()
    {
        var found = new List<int>();
        Play(Drying with { Plants = [.. Enumerable.Range(2, 5).Select(car => Changes(car, 440, TyreKind.Dry)), new(PlantKind.SlowPlace, 0, 5000, Place: 0.5f, Length: 0.1f, Strength: 0.15f)] }, 640, look: (race, simulator) =>
        {
            if (simulator.Time < 639) return;
            found.Clear();
            for (var part = 0; part < FieldScout.Parts; part++)
                if (race.Weather.IsDamp(part)) found.Add(part);
        });
        Assert.Equal([20, 21, 22, 23], found);
    }

    /// <summary>Without own dry laps, damp corners and the first dry tyres are measured with it.</summary>
    [Fact]
    public void The_games_reference_lap_is_known_exactly_in_every_part()
    {
        const int gt3 = 7;
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(Drying);
        var frame = new Frame();
        simulator.RunUntil(100, 1 / 60.0, frame, _ => race.Update(frame, simulator.Info));
        // On the line: already the new place, still the time of the old lap.
        simulator.Step(1 / 60.0, frame);
        (frame.Cars[gt3].LapFraction, frame.Cars[gt3].SimTimeAtPosition) = (0, simulator.Info.Driver(gt3)!.ReferenceLap);
        race.Update(frame, simulator.Info);
        var speed = Drying.Track.SpeedOf(DemoScript.Gt3);
        const int points = DemoTrack.Points / FieldScout.Parts;
        for (var part = 0; part < FieldScout.Parts; part++)
        {
            var seconds = speed.Skip(part * points).Take(points).Sum(at => Drying.Track.Length / DemoTrack.Points / at);
            Assert.Equal(seconds, race.Curves.ByModel(gt3, part / (float)FieldScout.Parts, (part + 1) / (float)FieldScout.Parts).Value, seconds * 0.01f);
        }
    }

    // ---- the sky ----

    private static WeatherSample Sky(byte wetness = 1, float rain = 0, float temp = 30) => WeatherSample.Unknown with { Wetness = wetness, Rain = rain, TrackTemp = temp };

    [Fact]
    public void Rain_that_comes_and_goes_is_one_shower()
    {
        var stage = LapsStage.Started(1);
        var weather = stage.Race.Weather;
        stage.Weather = Sky(rain: 0.2f);
        stage.Run(3);
        Assert.False(weather.Raining);      // a single wrong number is no rain
        stage.Run(4);
        Assert.True(weather.Raining);
        stage.Weather = Sky();
        stage.Run(40);
        Assert.True(weather.Raining);
        stage.Run(25);
        Assert.False(weather.Raining);
    }

    [Fact]
    public void The_games_steps_tell_where_the_track_goes()
    {
        var stage = LapsStage.Started(1);
        stage.Step = 0.5;
        stage.Run(60);
        Assert.Equal(TrackTrend.Steady, stage.Race.Weather.Track);
        stage.Weather = Sky(4, 0.2f);
        stage.Run(90);
        Assert.Equal(TrackTrend.GettingWetter, stage.Race.Weather.Track);
        stage.Run(700);
        Assert.Equal(TrackTrend.Steady, stage.Race.Weather.Track);      // it goes on raining, and nothing changes
        stage.Weather = Sky(3);
        stage.Run(1500);
        Assert.Equal(TrackTrend.Drying, stage.Race.Weather.Track);      // nobody adds water: it dries, also between two steps
        stage.Weather = Sky();
        stage.Run(90);
        Assert.Equal(TrackTrend.Steady, stage.Race.Weather.Track);
    }

    [Fact]
    public void In_less_rain_the_track_can_dry_too()
    {
        var stage = LapsStage.Started(1);
        stage.Step = 0.5;
        stage.Weather = Sky(5, 0.3f);
        stage.Run(900);
        Assert.Equal(TrackTrend.Steady, stage.Race.Weather.Track);
        stage.Weather = Sky(4, 0.1f);
        stage.Run(90);
        Assert.Equal(TrackTrend.Drying, stage.Race.Weather.Track);
        stage.Run(700);
        Assert.Equal((true, TrackTrend.Steady), (stage.Race.Weather.Raining, stage.Race.Weather.Track));      // as wet as this rain makes it
    }

    /// <summary>iRacing's reference lap moves with the water. It needs nobody else on the track.</summary>
    [Theory]
    [InlineData(4, -0.1f, TrackTrend.Drying)]
    [InlineData(4, 0, TrackTrend.Steady)]
    [InlineData(4, 0.1f, TrackTrend.GettingWetter)]
    [InlineData(1, 0.1f, TrackTrend.GettingWetter)]     // the first drops: the game still calls the track dry
    public void The_games_reference_lap_tells_it_long_before_the_next_step(byte wetness, float secondsPerMinute, TrackTrend expected)
    {
        var stage = LapsStage.Started(1);
        stage.Step = 0.5;
        stage.Weather = Sky(wetness);
        var lap = 97f;
        stage.Run(700, () => stage.Info = stage.Info with { Version = stage.Info.Version + 1, Drivers = [stage.Info.Drivers[0]! with { ReferenceLap = lap += secondsPerMinute / 120 }] });
        Assert.Equal(expected, stage.Race.Weather.Track);
    }

    /// <summary>From two recorded races in the rain: it dries for minutes, a shower comes, and two minutes later it is over. The word follows within two minutes, or it says the opposite of what he sees.</summary>
    [Fact]
    public void A_shower_turns_the_word_about_the_track_within_two_minutes()
    {
        var stage = LapsStage.Started(1);
        stage.Step = 0.5;
        var lap = 108f;
        Go(600, -0.09f, rain: 0);
        Assert.Equal(TrackTrend.Drying, stage.Race.Weather.Track);
        Go(120, 0.4f, rain: 0.2f);
        Assert.Equal(TrackTrend.GettingWetter, stage.Race.Weather.Track);
        Go(120, -0.14f, rain: 0);
        Assert.Equal(TrackTrend.Drying, stage.Race.Weather.Track);
        Go(180, 0, rain: 0.05f);
        Assert.Equal(TrackTrend.Steady, stage.Race.Weather.Track);

        void Go(double seconds, float secondsPerMinute, float rain)
        {
            stage.Weather = Sky(4, rain);
            stage.Run(seconds, () => stage.Info = stage.Info with { Version = stage.Info.Version + 1, Drivers = [stage.Info.Drivers[0]! with { ReferenceLap = lap += secondsPerMinute / 120 }] });
        }
    }

    /// <summary>The numbers of a recorded race in steady rain, one for every minute: "the track is getting wetter" for a tenth of a percent, and its step was the same until the flag.</summary>
    [Fact]
    public void In_steady_rain_the_reference_lap_goes_up_and_down_and_that_means_nothing()
    {
        float[] minutes = [229.82f, 229.73f, 229.65f, 229.60f, 229.58f, 229.60f, 229.63f, 229.68f, 229.73f, 229.77f, 229.81f, 229.86f, 229.90f, 229.79f, 229.66f, 229.52f, 229.51f, 229.62f, 229.72f, 229.74f, 229.62f, 229.49f, 229.44f];
        var stage = new LapsStage(1, at: -0.3) { Step = 0.5, Weather = Sky(5, 0.2f) };
        stage.Run(12);
        stage.Phase = SessionPhase.Racing;
        var from = stage.Time;
        stage.Run((minutes.Length - 1) * 60, () =>
        {
            var at = Math.Min((stage.Time - from) / 60, minutes.Length - 1.001);
            var lap = float.Lerp(minutes[(int)at], minutes[(int)at + 1], (float)(at % 1));
            stage.Info = stage.Info with { Version = stage.Info.Version + 1, Drivers = [stage.Info.Drivers[0]! with { ReferenceLap = lap }] };
            Assert.True(stage.Race.Weather.Track is TrackTrend.Steady or TrackTrend.Unknown, $"{stage.Race.Weather.Track} after {(stage.Time - from) / 60:F1} minutes");
        });
        Assert.Equal(TrackTrend.Steady, stage.Race.Weather.Track);
    }

    [Fact]
    public void Who_has_just_come_to_a_wet_track_does_not_claim_that_nothing_changes()
    {
        var stage = new LapsStage(1, at: 5.5, phase: SessionPhase.Racing) { Step = 0.5, Weather = Sky(4) };
        stage.Run(200);
        Assert.Equal(TrackTrend.Unknown, stage.Race.Weather.Track);
        stage.Run(100);
        Assert.Equal(TrackTrend.Steady, stage.Race.Weather.Track);
    }

    [Fact]
    public void The_track_temperature_is_compared_with_ten_minutes_ago()
    {
        var stage = LapsStage.Started(1);
        stage.Step = 0.5;
        var temp = 30f;
        stage.Run(400, () => stage.Weather = Sky(temp: temp -= 0.005f));
        Assert.True(float.IsNaN(stage.Race.Weather.TrackTempChange));
        stage.Run(400, () => stage.Weather = Sky(temp: temp -= 0.005f));
        Assert.Equal(-6, stage.Race.Weather.TrackTempChange, 0.1);
    }

    [Theory]
    [InlineData(0, 10, 0)]          // it comes from ahead
    [InlineData(180, -10, 0)]
    [InlineData(270, 0, 10)]        // from the left: it pushes to the right
    [InlineData(90, 0, -10)]
    public void Wind_is_told_as_the_car_feels_it(float fromDegrees, float head, float side)
    {
        const float heading = 0.7f;
        var stage = LapsStage.Started(1);
        stage.Cockpit = player => player.Heading = heading;
        stage.Weather = Sky() with { WindSpeed = 10, WindFrom = (heading + (fromDegrees * MathF.PI / 180)) % MathF.Tau };
        stage.Run(1);
        var weather = stage.Race.Weather;
        Assert.Equal((head, side), (MathF.Round(weather.HeadWind, 3) + 0f, MathF.Round(weather.SideWind, 3) + 0f));
        Assert.True(weather.WindMatters);
        stage.Weather = stage.Weather with { WindSpeed = 7.5f };
        stage.Run(1);
        Assert.True(weather.WindMatters);       // a lull
        stage.Weather = stage.Weather with { WindSpeed = 5 };
        stage.Run(1);
        Assert.False(weather.WindMatters);
    }

    [Fact]
    public void A_game_without_wind_has_none()
    {
        var stage = LapsStage.Started(1);
        stage.Cockpit = player => player.Heading = 1;
        stage.Run(1);
        Assert.True(float.IsNaN(stage.Race.Weather.HeadWind) && float.IsNaN(stage.Race.Weather.SideWind) && !stage.Race.Weather.WindMatters);
    }

    [Fact]
    public void Rubber_is_named_as_the_game_does()
    {
        var stage = LapsStage.Started(1);
        Assert.Equal("", stage.Race.Weather.Rubber);
        stage.Info = stage.Info with { Version = 2, RubberText = new Dictionary<int, string> { [0] = "moderately low usage" } };
        stage.Run(1);
        Assert.Equal("moderately low", stage.Race.Weather.Rubber);
        stage.Weather = Sky() with { Rubber = 0.5f };
        stage.Run(1);
        Assert.Equal("medium", stage.Race.Weather.Rubber);
    }

    /// <summary>To count down from there takes seconds, and the race thread would stand still so long.</summary>
    [Fact]
    public void A_senseless_number_of_the_session_does_not_hold_up_the_race()
    {
        var stage = LapsStage.Started(1);
        stage.Info = stage.Info with { Version = 2, RubberText = new Dictionary<int, string> { [0] = "low usage" } };
        stage.Cockpit = _ => stage.Frame.SessionIndex = int.MaxValue;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        stage.Run(1);
        Assert.Equal(("low", true), (stage.Race.Weather.Rubber, watch.Elapsed.TotalSeconds < 3));
    }

    [Theory]
    [InlineData("high usage", "carry over", "high")]
    [InlineData("low usage", "moderate carry over", "low")]
    [InlineData("", "slight carry over", "slight")]
    [InlineData("", "carry over", "")]
    [InlineData("low usage", "moderately high usage", "moderately high")]
    public void Carried_over_rubber_is_that_of_the_session_before(string before, string now, string expected)
    {
        var stage = new LapsStage(1, at: -0.3);
        stage.Info = stage.Info with { Sessions = [.. stage.Info.Sessions, new SessionItem(1, SessionKind.Race, "RACE", 3600, -1)], RubberText = new Dictionary<int, string> { [0] = before, [1] = now } };
        stage.Cockpit = _ => stage.Frame.SessionIndex = 1;
        stage.Run(8);
        Assert.Equal(expected, stage.Race.Weather.Rubber);
    }

    [Fact]
    public void A_forecast_is_used_until_the_sky_or_time_has_proved_it_wrong()
    {
        var stage = LapsStage.Started(1);
        stage.Step = 0.5;
        var weather = stage.Race.Weather;
        Assert.Equal((Trust.Unknown, true), (weather.ForecastTrust, float.IsNaN(weather.RainIn)));
        IReadOnlyList<RainPoint> plan = [new(0, stage.Time + 300, 0, 0, false), new(stage.Time + 300, stage.Time + 4000, 0.8f, 0.3f, false)];
        weather.Take(plan);
        Assert.Same(plan, weather.Forecast);
        Assert.Equal((Trust.Estimated, 300f), (weather.ForecastTrust, weather.RainIn));
        stage.Run(400);
        Assert.Equal((Trust.Estimated, 0f), (weather.ForecastTrust, weather.RainIn));
        stage.Run(600);
        Assert.Equal(Trust.Old, weather.ForecastTrust);      // ten minutes late and still dry
        weather.Take([new(stage.Time, stage.Time + 9000, 0.2f, float.NaN, true)]);
        Assert.Equal((Trust.Estimated, true), (weather.ForecastTrust, float.IsNaN(weather.RainIn)));
        stage.Run(1900);
        Assert.Equal(Trust.Old, weather.ForecastTrust);      // read aloud half an hour ago
    }

    [Fact]
    public void Rain_that_is_forecast_soon_opens_the_question_before_it_falls()
    {
        var stage = LapsStage.Started(1);
        stage.Run(10);
        Assert.False(stage.Race.Weather.Crossover.Active);
        stage.Race.Weather.Take([new(stage.Time + 400, stage.Time + 4000, 0.8f, 0.3f, true)]);
        stage.Run(10);
        Assert.Equal((true, TyreKind.Unknown), (stage.Race.Weather.Crossover.Active, stage.Race.Weather.Crossover.Better));
    }
}
