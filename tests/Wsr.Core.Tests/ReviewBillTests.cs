using Wsr.Core.Demo;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;

namespace Wsr.Core.Tests;

/// <summary>The race bill: it adds up for every pair of cars, and every second stands in the right line.</summary>
public sealed class ReviewBillTests
{
    private const double Green = 100;

    [Theory]
    [InlineData("dry")]
    [InlineData("lmu")]
    [InlineData("drying")]
    [InlineData("late")]
    public void Every_bill_adds_up_to_the_tenth_and_to_the_real_gap_at_the_line(string kind)
    {
        var script = kind switch
        {
            "lmu" => DemoScript.Dry with { Sim = Sim.LeMansUltimate, Seed = 5, PassCost = [0.1f, 0.3f] },
            "drying" => DemoScript.Drying with { Weather = [new(0, 5, 0.3f), new(250, 4, 0.1f), new(450, 3, 0), new(600, 2, 0), new(800, 1, 0)] },
            _ => DemoScript.Dry,
        };
        var simulator = new RaceSimulator(script with { RaceSeconds = 900, FuelAtStart = 0.25f });
        var race = new RaceState(NoKnowledge.Instance);
        var frame = new Frame();
        // Somebody who comes late has not seen the first laps and the first stops.
        simulator.RunUntil(kind == "late" ? 430 : 0, 0.25, frame, _ => { });
        simulator.RunUntil(1130, 0.25, frame, _ => race.Update(frame, simulator.Info));
        var cars = Enumerable.Range(0, simulator.CarCount).Select(car => BillCar.Of(race, car)).ToArray();
        var pairs = 0;
        for (var mine = 0; mine < cars.Length; mine++)
        {
            for (var other = 0; other < cars.Length; other++)
            {
                if (mine == other || RaceBill.Between(cars[mine], cars[other], race.Session.GreenAt) is not { } bill) continue;
                pairs++;
                Assert.Equal(Tenths(bill.Gap), Sum(bill));
                // The first crossing is the start of the formation lap.
                var truth = simulator.LineCrossings(mine)[bill.Laps] - simulator.LineCrossings(other)[bill.Laps];
                Assert.InRange(bill.Gap - truth, -0.09, 0.09);
            }
        }
        // In the few laps that somebody has seen who came late, some have none that is free.
        Assert.InRange(pairs, cars.Length * (cars.Length - 1) / (kind == "late" ? 2 : 1), cars.Length * (cars.Length - 1));
        Assert.Contains(cars, car => car.Stops.Length > 0);
    }

    [Fact]
    public void Steady_slowness_is_pace_and_not_trouble()
    {
        var bill = Between(new Drive(20) { Lap = 91.5 }, new Drive(20));
        Assert.Equal((30f, 30f), (bill.Gap, In(bill, BillPart.Pace)));
        Assert.All(bill.Lines.Where(line => line.Part != BillPart.Pace), line => Assert.Equal(0, line.Seconds));
        Assert.Equal((91.5f, 90f), (bill.Lines[0].Mine, bill.Lines[0].Theirs));
    }

    [Fact]
    public void Slow_laps_stop_and_the_laps_around_it_have_lines_of_their_own()
    {
        var mine = new Drive(20) { More = { [5] = 10, [6] = 7, [12] = 20 } };
        mine.Stop(lap: 9, lane: 40, inLap: 3, outLap: 5);
        var bill = Between(mine, new Drive(20) { More = { [15] = 4 } });
        Assert.Equal((33f, 40f, 8f, 0f), (In(bill, BillPart.SlowLaps), In(bill, BillPart.PitLane), In(bill, BillPart.InAndOutLaps), In(bill, BillPart.Pace)));
        Assert.Equal(81, bill.Gap);
        var slow = bill.Lines.Single(line => line.Part == BillPart.SlowLaps);
        Assert.Equal((3, 1), (slow.MyCount, slow.TheirCount));
    }

    /// <summary>Whoever stops once more does not drive the road beside the lane once more.</summary>
    [Fact]
    public void An_extra_stop_costs_the_lane_less_the_road_beside_it()
    {
        var (mine, theirs) = (new Drive(30), new Drive(30));
        foreach (var lap in (int[])[10, 20]) mine.Stop(lap, lane: 40, inLap: 1 - 4.5, outLap: 1 - 4.5);
        theirs.Stop(15, lane: 40, inLap: 1 - 4.5, outLap: 1 - 4.5);
        var bill = RaceBill.Between(mine.Car(), theirs.Car(), Green, road: 0.1f)!;
        Assert.Equal((33f, 31f, 2f), (bill.Gap, In(bill, BillPart.PitLane), In(bill, BillPart.InAndOutLaps)));
        bill = Between(mine, theirs);
        Assert.Equal((33f, 40f, -7f), (bill.Gap, In(bill, BillPart.PitLane), In(bill, BillPart.InAndOutLaps)));
    }

    [Fact]
    public void A_lap_a_little_slower_is_only_lap_to_lap()
    {
        var bill = Between(new Drive(20) { More = { [7] = 2.6 } }, new Drive(20));
        Assert.Equal((2.6f, 0f), (In(bill, BillPart.LapToLap), In(bill, BillPart.SlowLaps)));
    }

    [Fact]
    public void The_place_on_the_grid_is_in_the_first_lap()
    {
        var bill = Between(new Drive(12) { More = { [1] = 14.2 } }, new Drive(12) { More = { [1] = 2 } });
        Assert.Equal((12.2f, 12.2f), (bill.Gap, In(bill, BillPart.FirstLap)));
    }

    [Fact]
    public void Laps_under_yellow_are_neither_slow_nor_normal()
    {
        var (mine, theirs) = (new Drive(30), new Drive(30));
        for (var lap = 10; lap < 18; lap++) (mine.More[lap], theirs.More[lap], mine.Marks[lap], theirs.Marks[lap]) = (45, 48, LapMarks.Neutralised, LapMarks.Neutralised);
        var bill = Between(mine, theirs);
        Assert.Equal((-24f, 0f, 0f), (In(bill, BillPart.Yellow), In(bill, BillPart.SlowLaps), In(bill, BillPart.Pace)));
    }

    /// <summary>Eight laps under yellow would turn the middle one of the nearest nine into a yellow lap.</summary>
    [Fact]
    public void Only_free_laps_say_what_is_normal()
    {
        var mine = new Drive(30);
        for (var lap = 10; lap < 18; lap++) (mine.More[lap], mine.Marks[lap]) = (45, LapMarks.Neutralised);
        mine.Stop(lap: 20, lane: 30, inLap: 9, outLap: 9);
        Assert.Equal(90, Between(mine, new Drive(30)).Lines[0].Mine);
    }

    [Fact]
    public void They_are_compared_up_to_the_last_lap_that_both_have_finished()
    {
        var bill = Between(new Drive(17) { Lap = 95 }, new Drive(20));
        Assert.Equal((17, 85f), (bill.Laps, bill.Gap));
        Assert.Equal("The other car drove 3 more laps after that.", BillWords.Reach(bill, myLaps: 17));
        Assert.Equal("The other car did not drive further, you drove 1 more lap.", BillWords.Reach(Between(new Drive(18), new Drive(17)), myLaps: 18));
        Assert.Equal("", BillWords.Reach(Between(new Drive(17), new Drive(17)), myLaps: 17));
        Assert.Equal((17, -85f), (Between(new Drive(20), new Drive(17) { Lap = 95 }).Laps, Between(new Drive(20), new Drive(17) { Lap = 95 }).Gap));
    }

    [Fact]
    public void Laps_that_nobody_saw_are_told_and_not_explained()
    {
        var mine = new Drive(20) { More = { [8] = 30 }, Unseen = { 7, 8 } };
        var bill = Between(mine, new Drive(20));
        // Lap 9 is the first one after the hole, so it carries what was in it.
        Assert.Equal((30f, 30f, 0f), (bill.Gap, In(bill, BillPart.NotSeen), In(bill, BillPart.SlowLaps)));
        Assert.Equal(3, bill.Lines.Single(line => line.Part == BillPart.NotSeen).MyCount);
        Assert.Equal("The app has not seen every lap. What was lost or won there has a line of its own.", BillWords.Reach(bill, myLaps: 20));
    }

    [Fact]
    public void A_line_that_was_not_seen_is_worked_out_from_the_next_lap()
    {
        var mine = new Drive(20) { Marks = { [7] = LapMarks.Incomplete }, Late = { [7] = 4 } };
        var bill = Between(mine, new Drive(20));
        Assert.Equal((0f, 0f, 0f), (bill.Gap, In(bill, BillPart.NotSeen), In(bill, BillPart.LapToLap)));
    }

    [Fact]
    public void Whoever_came_late_to_a_race_without_a_clock_still_gets_the_real_gap()
    {
        var mine = new Drive(20) { Lap = 91, Unseen = { 1, 2, 3, 4, 5 } };
        var theirs = new Drive(20) { Unseen = { 1, 2, 3 } };
        var bill = RaceBill.Between(mine.Car(), theirs.Car(), double.NaN)!;
        Assert.Equal((20f, 20f, 0f), (bill.Gap, In(bill, BillPart.Pace), In(bill, BillPart.NotSeen)));
        Assert.Equal(Tenths(bill.Gap), Sum(bill));
    }

    [Fact]
    public void Two_laps_say_nothing_about_what_is_normal()
    {
        Assert.Null(RaceBill.Between(new Drive(3).Car(), new Drive(20).Car(), Green));
        Assert.Null(RaceBill.Between(new Drive(0).Car(), new Drive(20).Car(), Green));
        Assert.NotNull(RaceBill.Between(new Drive(4).Car(), new Drive(20).Car(), Green));
    }

    [Fact]
    public void Small_change_does_not_get_lost_in_rounding()
    {
        var mine = new Drive(20) { Lap = 90.002, More = { [1] = 0.04, [6] = 0.04, [12] = 2.84 } };
        mine.Stop(lap: 9, lane: 33.04, inLap: 0.03, outLap: 0.01);
        var bill = Between(mine, new Drive(20));
        Assert.Equal(360, Tenths(bill.Gap));
        Assert.Equal(Tenths(bill.Gap), Sum(bill));
        Assert.All(bill.Lines, line => Assert.InRange(line.Seconds - (line.Part == BillPart.Pace ? 20 * (line.Mine - line.Theirs) : line.Mine - line.Theirs), -0.101, 0.101));
    }

    /// <summary>The two laps around each of them were 27 and 37 s longer than normal ones. That is what the penalties cost, not only the way through the lane, for which the road beside it would have taken nine.</summary>
    [Fact]
    public void A_drive_through_is_told_as_a_penalty_and_a_stop_is_not()
    {
        var mine = new Drive(30) { Penalty = new PenaltyNote(PenaltyKind.StopAndGo, PenaltyReason.PitSpeeding, Green + (90 * 14), true) };
        mine.Stop(lap: 5, lane: 27, stand: 0);
        mine.Stop(lap: 10, lane: 60, stand: 33, fuel: 60);
        mine.Stop(lap: 20, lane: 37, stand: 10);
        mine.Stop(lap: 25, lane: 41, stand: 14);
        var bill = RaceBill.Between(mine.Car(), new Drive(30).Car(), Green, road: 0.1f)!;
        var penalties = bill.Lines.Single(line => line.Part == BillPart.Penalties);
        Assert.Equal((2, 27f + 37, true), (penalties.MyCount, penalties.Seconds, penalties.IsEstimate));
        Assert.Equal(27 + 60 + 37 + 41 - 36, In(bill, BillPart.PitLane));
        Assert.Equal(Tenths(bill.Gap), Sum(bill));
    }

    /// <summary>The game tells nothing about the fuel of the others.</summary>
    [Fact]
    public void A_short_stop_of_somebody_else_is_no_penalty_only_because_we_do_not_know_what_was_done()
    {
        var other = new Drive(30) { Penalty = new PenaltyNote(PenaltyKind.Unknown, PenaltyReason.Unknown, Green + 500, true) };
        other.Stop(lap: 10, lane: 40, stand: 13, fuel: float.NaN);
        Assert.DoesNotContain(Between(new Drive(30), other).Lines, line => line.Part == BillPart.Penalties);
    }

    [Fact]
    public void A_stop_only_for_energy_is_no_penalty()
    {
        var mine = new Drive(30) { Penalty = new PenaltyNote(PenaltyKind.Unknown, PenaltyReason.TrackLimits, Green + 500, true) };
        mine.Stop(lap: 10, lane: 40, stand: 25, fuel: 0.1f, energy: 60);
        Assert.DoesNotContain(Between(mine, new Drive(30)).Lines, line => line.Part == BillPart.Penalties);
    }

    [Fact]
    public void The_sentences_say_what_decided_it_and_what_worked_against_that()
    {
        var mine = new Drive(97) { Lap = 96.2, More = { [30] = 9, [60] = 9 } };
        var winner = new Drive(97) { Lap = 94.6, More = { [20] = 12, [21] = 12, [40] = 12, [80] = 12 } };
        var bill = Between(mine, winner) with { Place = 1, Number = "31" };
        Assert.Equal("125.2 s behind the winner", BillWords.Result(Race(place: 4), bill));
        Assert.Equal("Pace cost the most: 1.6 s on every normal lap.", BillWords.Reason(bill));
        var fast = Between(winner, mine) with { Place = 2 };
        Assert.Equal("You won by 125.2 s", BillWords.Result(Race(place: 1), fast));
        Assert.Equal("Pace brought the most: 1.6 s on every normal lap.", BillWords.Reason(fast));

        mine = new Drive(40) { Lap = 90.3 };
        mine.Stop(lap: 20, lane: 30, inLap: 2, outLap: 2);
        winner = new Drive(40);
        foreach (var lap in (int[])[10, 30]) winner.Stop(lap, lane: 30, inLap: 2, outLap: 2);
        bill = Between(mine, winner) with { Place = 3 };
        Assert.Equal("22.0 s ahead of P3", BillWords.Result(Race(place: 2), bill));
        Assert.Equal("The pit lane brought the most: 30.0 s, 1 visit against 2. Pace took 12.0 s.", BillWords.Reason(bill));
    }

    [Fact]
    public void Whoever_joins_late_gets_the_numbers_but_no_verdict()
    {
        // The other car made its stop before we came: "the pit lane cost the most" would be wrong.
        var bill = new RaceBill { Place = 1, Laps = 38, TheirLaps = 40, Gap = 25.8f, Lines = [new(BillPart.Pace, 2, 94.1f, 94, 38, 38), new(BillPart.PitLane, 35.8f, 35.8f, 0, 1, 0), new(BillPart.NotSeen, -12, 3, 15, 32, 31)] };
        Assert.Equal("The app saw only 6 of 38 laps, too few to say what decided it.", BillWords.Reason(bill));
        Assert.Equal("The pit lane cost the most: 35.8 s, 1 visit against none.", BillWords.Reason(bill with { Lines = [.. bill.Lines.Take(2)] }));
        Assert.Equal("After lap 38 the app has not seen both of you at the line. The app has not seen every lap. What was lost or won there has a line of its own.", BillWords.Reach(bill, myLaps: 39));
    }

    [Fact]
    public void Two_equal_cars_are_level()
    {
        var bill = Between(new Drive(10), new Drive(10)) with { Number = "7" };
        Assert.Equal(("Level with car 7 at the line", "Nothing between the two of you."), (BillWords.Result(Race(place: 0), bill), BillWords.Reason(bill)));
    }

    [Fact]
    public void A_race_is_won_by_the_gap_to_the_second_and_only_at_the_flag()
    {
        var bill = Between(new Drive(30), new Drive(30) { Lap = 91.5 }) with { Place = 2 };
        Assert.Equal(["You won by 45.0 s.", "Pace brought the most: 1.5 s on every normal lap."], BillWords.Headline(Race(place: 1), bill));
        Assert.Equal("45.0 s ahead of P3", BillWords.Result(Race(place: 1), bill with { Place = 3 }));
        Assert.Equal(["Your race ended on lap 31.", "At that time: 45.0 s ahead of P2.", "Pace brought the most: 1.5 s on every normal lap."], BillWords.Headline(Race(place: 1) with { End = SessionEnd.Retired, Laps = 30 }, bill));
        // Nobody has won yet when he leaves.
        Assert.Equal("45.0 s behind the leader", BillWords.Result(Race(place: 5) with { End = SessionEnd.Left }, bill with { Gap = 45, Place = 1 }));
    }

    [Fact]
    public void Where_on_the_lap_is_told_only_when_it_explains_the_pace_of_the_whole_race()
    {
        var bill = Between(new Drive(20) { Lap = 91 }, new Drive(20)) with { Places = [new Place(PlaceKind.Turn, 5, "", 0.4f), new Place(PlaceKind.Share, 0, "", 0.78f)] };
        Assert.Equal("", BillWords.OnTheLap(bill));
        Assert.Equal("Much of the pace you lost is in turn 5 and at 78 % of the lap.", BillWords.OnTheLap(bill with { Sections = [0.9f, 0.2f] }));
        Assert.Equal("The pace you lost is spread over the whole lap.", BillWords.OnTheLap(bill with { Sections = [0.9f, 0.2f], Places = [] }));
        foreach (var other in (float[][])[[-0.8f, 0.1f], [0.2f, 0.1f], [2, 0.4f]]) Assert.Equal("", BillWords.OnTheLap(bill with { Sections = other }));
        bill = Between(new Drive(20) { Lap = 90.01 }, new Drive(20)) with { Sections = [0.3f, -0.32f] };
        Assert.Equal("On a normal lap there was next to nothing between the two of you.", BillWords.OnTheLap(bill));
    }

    [Fact]
    public void A_loss_in_two_short_places_is_found_and_an_even_one_is_not()
    {
        var track = new RaceState(NoKnowledge.Instance).Track;
        var sections = new float[20];
        Array.Fill(sections, 0.02f);
        Assert.Empty(RaceBills.PlacesIn(track, sections));
        (sections[16], sections[18]) = (0.3f, 0.2f);
        Assert.Equal([0.825f, 0.925f], RaceBills.PlacesIn(track, sections).Select(place => place.Fraction));
        // Whoever was faster on the whole wants to know where he won, not where the little rest was lost.
        float[] won = [.. sections.Select(lost => -lost)];
        won[3] = 0.15f;
        Assert.Equal([0.825f, 0.925f], RaceBills.PlacesIn(track, won).Select(place => place.Fraction));
        Assert.Empty(RaceBills.PlacesIn(track, []));
        Assert.Empty(RaceBills.PlacesIn(track, [float.NaN, float.NaN]));
    }

    /// <summary>One car takes some seconds more in one piece of the lap, but only in the first half of the race: its last laps are as good as those of the other.</summary>
    [Fact]
    public void Where_on_the_lap_is_about_the_whole_race_and_not_about_the_last_laps()
    {
        var simulator = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp, 2)], Player = 1, RaceSeconds = 1500, Formation = 20, Noise = 0, Plants = [new Plant(PlantKind.SlowPlace, 0, 750, Car: 1, Place: 0.4f, Length: 0.1f, Strength: 0.2f)] });
        var (race, frame, notes) = (new RaceState(NoKnowledge.Instance), new Frame(), new SectionNotes());
        simulator.RunUntil(1400, 0.25, frame, _ =>
        {
            race.Update(frame, simulator.Info);
            notes.Follow(race);
        });
        var whole = RaceBills.Of(race, 1, _ => 0, notes)()[0];
        var last = RaceBills.Of(race, 1, _ => 0)()[0];
        Assert.InRange(whole.Sections[8] + whole.Sections[9] - last.Sections[8] - last.Sections[9], 0.6f, 2);
        Assert.InRange(whole.Sections.Take(8).Sum() - last.Sections.Take(8).Sum(), -0.2f, 0.2f);
    }

    /// <summary>From the tenth minute on the driver is much slower in one place. The other one has gone home by then.</summary>
    [Fact]
    public void Who_has_left_is_compared_only_with_the_laps_that_he_has_driven()
    {
        var lost = Followed(DemoScript.Dry with { Field = [(DemoScript.Gtp, 2)], Player = 1, RaceSeconds = 2000, Formation = 20, Noise = 0, Plants = [new Plant(PlantKind.SlowPlace, 700, 9999, Car: 1, Place: 0.4f, Length: 0.1f, Strength: 0.4f)] },
            until: 1700, change: (frame, time) => frame.Cars[0] = time > 690 ? CarSample.Unknown : frame.Cars[0]).Against(0);
        Assert.Equal(20, lost.Length);
        Assert.All(lost, one => Assert.InRange(one, -0.1f, 0.1f));
    }

    [Fact]
    public void In_practice_nobody_is_followed() =>
        Assert.Empty(Followed(DemoScript.Dry with { Field = [(DemoScript.Gtp, 2)], Player = 1, Formation = 5 }, until: 700, info => info with { Sessions = [new SessionItem(0, SessionKind.Practice, "PRACTICE", 3600, -1)] }).Against(0));

    private static SectionNotes Followed(DemoScript script, double until, Func<RaceInfo, RaceInfo>? facts = null, Action<Frame, double>? change = null)
    {
        var (simulator, race, frame, notes) = (new RaceSimulator(script), new RaceState(NoKnowledge.Instance), new Frame(), new SectionNotes());
        var info = facts?.Invoke(simulator.Info) ?? simulator.Info;
        simulator.RunUntil(until, 0.25, frame, _ =>
        {
            change?.Invoke(frame, simulator.Time);
            race.Update(frame, info);
            notes.Follow(race);
        });
        return notes;
    }

    private static SessionRecord Race(int place) => new() { End = SessionEnd.Finished, ClassPlace = place };

    private static RaceBill Between(Drive mine, Drive theirs)
    {
        var bill = RaceBill.Between(mine.Car(), theirs.Car(), Green)!;
        Assert.Equal(Tenths(bill.Gap), Sum(bill));
        return bill;
    }

    private static float In(RaceBill bill, BillPart part) => bill.Lines.FirstOrDefault(line => line.Part == part).Seconds;

    private static int Tenths(float seconds) => (int)MathF.Round(seconds * 10);

    private static int Sum(RaceBill bill) => bill.Lines.Where(line => !line.IsEstimate).Sum(line => Tenths(line.Seconds));

    /// <summary>A race made up lap by lap.</summary>
    private sealed class Drive(int laps)
    {
        private readonly List<PitStop> _stops = [];

        public double Lap { get; init; } = 90;
        /// <summary>Seconds more than the normal lap, by lap.</summary>
        public Dictionary<int, double> More { get; } = [];
        public Dictionary<int, LapMarks> Marks { get; } = [];
        /// <summary>So much later than in truth was the end of a lap noticed.</summary>
        public Dictionary<int, double> Late { get; } = [];
        public HashSet<int> Unseen { get; } = [];
        public PenaltyNote Penalty { get; init; } = new(PenaltyKind.Unknown, PenaltyReason.Unknown, double.NaN, false);

        /// <summary>In at the end of this lap, half of the lane before the line and half of it after.</summary>
        public void Stop(int lap, double lane, double inLap = 0, double outLap = 0, float stand = 20, float fuel = 0, float energy = float.NaN)
        {
            (More[lap], More[lap + 1]) = (inLap + (lane / 2), outLap + (lane / 2));
            (Marks[lap], Marks[lap + 1]) = (LapMarks.In, LapMarks.Out);
            _stops.Add(new PitStop(lap, EndOf(lap) - (lane / 2), (float)lane, stand, 'D', 'D', false, fuel, energy, false, float.NaN, float.NaN));
        }

        private double EndOf(int lap) => Green + (lap * Lap) + More.Where(more => more.Key <= lap).Sum(more => more.Value);

        public BillCar Car() => new([.. Enumerable.Range(1, laps).Where(lap => !Unseen.Contains(lap)).Select(lap => new LapRecord(lap, (float)(Lap + More.GetValueOrDefault(lap)), Marks.GetValueOrDefault(lap), EndOf(lap) + Late.GetValueOrDefault(lap), 'D', 1, 1, 1, 2, 50, float.NaN, 30, 0))], [.. _stops], Penalty);
    }
}
