using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The learned track against the track that the simulated cars really drive on.</summary>
public sealed class TrackTests
{
    private const float Metres = 5423;

    /// <summary>Three corners on 2.2 km.</summary>
    internal static readonly DemoTrack Small = new("Small Park", 2200, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45));

    private static void AssertBends(TrackModel track)
    {
        var bends = DemoTrack.Default.Bends;
        Assert.Equal(bends.Count, track.Corners.Count);
        for (var i = 0; i < bends.Count; i++)
        {
            var (corner, bend) = (track.Corners[i], bends[i]);
            Assert.Equal((i + 1, i + 1, bend.Radius > 0), (corner.Number, corner.Official, corner.Left));
            Assert.InRange(corner.Entry * Metres, (bend.Start * Metres) - 30, (bend.Start * Metres) + 30);
            Assert.InRange(corner.Apex * Metres, bend.Start * Metres, (bend.Start * Metres) + bend.Length);
            Assert.InRange(corner.Exit, corner.Apex, corner.Apex + 0.03f);
            Assert.InRange(corner.BrakingStart, corner.Entry - 0.03f, corner.Apex);
        }
    }

    /// <summary>
    /// A straight of twenty seconds, with a flat bend three seconds before he brakes. There is time for a word before the bend, and it can only be about the corner that comes. When he has to
    /// slow down in that bend, the word would be taken for it.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_word_about_a_corner_may_come_before_a_flat_bend_but_not_before_another_corner(bool slows, bool hasRoom)
    {
        const int steps = 1000;
        var work = Enumerable.Range(0, steps).Select(step => (byte)(step is (>= 470 and < 480) or (>= 500 and < 560) || step < 300 ? 3 : 0)).ToArray();
        var pace = new TrackPace(new TrackLap(5, [.. Enumerable.Repeat(0.1f, steps)], work), [Taken(0.47f, slows), Taken(0.5f, slows: true)]);
        var calm = pace.LastCalm(0.32f, before: 0.5f, seconds: 3, busy: false, slower: 1, earlier: 0);
        Assert.Equal(hasRoom, calm.Seconds >= 3);
        if (!hasRoom) return;
        // From now on, and it ends a second and a half before the bend.
        Assert.Equal((0, 13.5f), (calm.StartsIn, MathF.Round(calm.Seconds, 1)));

        static Corner Taken(float brakes, bool slows) => new() { BrakingStart = brakes, Entry = brakes + 0.005f, Apex = brakes + 0.008f, Exit = brakes + 0.01f, Slows = slows };
    }

    [Fact]
    public void Every_corner_is_found_where_it_is_and_the_first_lap_is_only_a_draft()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp));
        var track = evening.Race.Track;
        evening.RunLaps(0.9);
        Assert.Empty(track.Corners);
        Assert.Equal(PlaceKind.Share, track.PlaceAt(0.3f).Kind);
        evening.RunLaps(1.2);
        Assert.False(track.Ready);
        Assert.Equal(11, track.Corners.Count);
        Assert.Equal(400, track.Outline.Count);
        // The list of the circuit fits already: its numbers are right at once.
        Assert.Equal((PlaceKind.Turn, 5), (track.PlaceAt(track.Corners[4].Apex).Kind, track.PlaceAt(track.Corners[4].Apex).Turn));
        Assert.False(float.IsNaN(track.SecondsToBraking));
        evening.RunLaps(3.1);
        Assert.True(track.Ready);
        AssertBends(track);
        var speed = DemoTrack.Default.SpeedOf(DemoScript.Gtp);
        // A full tank makes the car a little slower than the track allows.
        Assert.All(track.Corners, corner => Assert.InRange(corner.ApexSpeed / DemoTrack.Default.At(speed, corner.Apex), 0.96f, 1.01f));
    }

    [Fact]
    public void Laps_behind_the_safety_car_show_the_way_but_promise_nothing()
    {
        // The formation lap ends just before the line, as in a real rolling start. Nobody has been here before.
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Formation = 188 });
        var (track, sim) = (evening.Race.Track, evening.Truth);
        Assert.InRange(sim.Distance(0), -0.01, 0);
        evening.RunLaps(1.1);
        // The road and its corners, but nothing about how he takes them.
        Assert.Equal((400, 11, false), (track.Outline.Count, track.Corners.Count, track.Ready));
        Assert.Null(track.Pace);
        // Where he rolled along on the formation lap he brakes hard now.
        evening.RunLaps(1.95, _ => Assert.Equal((true, QuietStretch.Unknown), (float.IsNaN(track.SecondsToBraking), track.NextQuiet(3))));
        Assert.True(sim.Time > 188 + 80);
        // One lap after the start there is a draft.
        evening.RunLaps(2);
        Assert.Equal((false, 11), (track.Ready, track.Corners.Count));
        Assert.InRange(track.Pace!.Lap, 80, 100);
    }

    [Fact]
    public void Corners_keep_their_numbers_from_evening_to_evening_and_from_car_to_car()
    {
        var shelf = new KeptKnowledge();
        var first = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        first.RunLaps(3.1);
        var learned = first.Race.Track.Corners;
        first.RunLaps(5.1);
        Assert.Equal(learned.Select(corner => (corner.Number, corner.Entry)), first.Race.Track.Corners.Select(corner => (corner.Number, corner.Entry)));
        first.Race.End();

        // The same car knows at once where it brakes; the other one knows the corners and learns its own braking points.
        var second = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        second.Run(20);
        Assert.True(second.Race.Track.Ready);
        AssertBends(second.Race.Track);
        Assert.True(second.Race.Track.SecondsToBraking > 0);
        Assert.Equal(400, second.Race.Track.Outline.Count);

        var other = new TrackEvening(TrackEvening.Alone(DemoScript.Gt3), shelf);
        other.Run(20);
        Assert.True(other.Race.Track.Ready);
        Assert.True(float.IsNaN(other.Race.Track.SecondsToBraking));
        var before = other.Race.Track.Corners;
        other.RunLaps(2.1);
        AssertBends(other.Race.Track);
        Assert.NotEqual(before[0].BrakingStart, other.Race.Track.Corners[0].BrakingStart);
        Assert.True(other.Race.Track.Corners[0].ApexSpeed < before[0].ApexSpeed);
    }

    [Fact]
    public void One_clean_lap_is_enough_for_the_next_session_and_an_unclean_one_is_not()
    {
        var shelf = new KeptKnowledge();
        var practice = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        practice.RunLaps(1.2);
        practice.Race.End();
        Assert.Null(shelf.Load(new KnowledgeKey("lap-dry", Sim.IRacing, "demo-park", DemoScript.Gtp.CarPath), TrackJson.Default.TrackPaceDocument));
        var qualifying = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        qualifying.Run(20);
        // The shape of any lap is good enough for a map with the numbers of its corners, but not for a word about how he drives them.
        Assert.Equal((false, 11, 400), (qualifying.Race.Track.Ready, qualifying.Race.Track.Corners.Count, qualifying.Race.Track.Outline.Count));
        Assert.Null(qualifying.Race.Track.Pace);
        qualifying.RunLaps(2.1);
        Assert.False(qualifying.Race.Track.Ready);
        qualifying.Race.End();
        var race = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        race.Run(20);
        Assert.True(race.Race.Track.Ready);
        AssertBends(race.Race.Track);
    }

    /// <summary>In a recorded practice the corners of the first lap were there, and then came laps on which nobody could see one. Every lap ended with an error.</summary>
    [Fact]
    public void Laps_without_a_single_corner_take_no_known_ones_away()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp));
        var track = evening.Race.Track;
        evening.RunLaps(1);
        evening.Edit = frame => frame.Player.YawRate = 0;
        evening.RunLaps(1.2);
        Assert.Equal(11, track.Corners.Count);
        evening.RunLaps(5, _ => Assert.Equal(11, track.Corners.Count));
        evening.Edit = null;
        evening.RunLaps(8.1);
        Assert.True(track.Ready);
        AssertBends(track);
    }

    [Fact]
    public void A_track_that_was_rebuilt_is_learned_anew()
    {
        var shelf = new KeptKnowledge();
        var old = new DemoTrack("Demo Park", Metres, new Bend(0.1f, 90, 45), new Bend(0.3f, 90, 50), new Bend(0.6f, 100, -60), new Bend(0.8f, 80, 40));
        var before = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Track = old }, shelf);
        before.RunLaps(3.1);
        Assert.Equal(4, before.Race.Track.Corners.Count);
        before.Race.End();
        var now = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        // The car soon points elsewhere than the old road leads, so nobody has to wait for clean laps.
        now.RunLaps(2.1);
        // Assert.Equal(4, now.Race.Track.Corners.Count);  // 261229-190633 CLA
        Assert.Equal((11, 1), (now.Race.Track.Corners.Count, now.Race.Track.Mistaken));  // 261229-190633 CLA
        now.RunLaps(3.1);
        AssertBends(now.Race.Track);
    }

    /// <summary>His words: "if there are several layouts load all of them, try to find the right one from the session, else adjust when I am driving and keep the correct one".</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Every_layout_under_one_name_is_kept_and_the_right_one_comes_back(Sim sim)
    {
        var shelf = new KeptKnowledge();
        // Four quarters of a circle: a square to the right, one to the left, a longer one.
        DemoTrack right = Square(3000, -60), left = Square(3000, 60), longer = Square(3400, -60);
        foreach (var track in (DemoTrack[])[right, left, longer])
        {
            var evening = Evening(track);
            evening.RunLaps(3.1);
            AssertRoad(evening);
            evening.Race.End();
        }
        Assert.Equal(2, shelf.Load(new KnowledgeKey("layouts", sim, "demo-park"), TrackJson.Default.LayoutsDocument)!.Others.Count);

        // The length finds the one of last time and the longer one at once, also when another one was driven since.
        var again = Evening(longer);
        again.Run(15);
        Assert.Equal((400, 0), (again.Race.Track.Outline.Count, again.Race.Track.Mistaken));
        AssertRoad(again);
        again.Race.End();

        // These two are of one length. The newer one is shown first, and after the first corner the other one.
        var other = Evening(right);
        other.Run(15);
        Assert.Equal(400, other.Race.Track.Outline.Count);
        other.RunLaps(0.45);
        Assert.Equal((400, 1), (other.Race.Track.Outline.Count, other.Race.Track.Mistaken));
        AssertRoad(other);
        other.RunLaps(2.1);
        Assert.Equal(1, other.Race.Track.Mistaken);
        AssertRoad(other);
        other.Race.End();
        // Nothing was lost on the way.
        Assert.Equal(2, shelf.Load(new KnowledgeKey("layouts", sim, "demo-park"), TrackJson.Default.LayoutsDocument)!.Others.Count);

        // One that nobody knows yet: the wrong map goes, and after a lap the right one is there.
        // A long one: two half circles to the right, and the car goes south where the square goes east.
        DemoTrack fresh = new("Demo Park", 3000, new Bend(0.02f, 80 * MathF.PI * 1.2f, -80), new Bend(0.52f, 80 * MathF.PI * 1.2f, -80));
        var first = Evening(fresh);
        first.RunLaps(0.6);
        Assert.Equal((0, 1), (first.Race.Track.Outline.Count, first.Race.Track.Mistaken));
        first.RunLaps(3.1);
        AssertRoad(first);
        first.Race.End();
        Assert.Equal(3, shelf.Load(new KnowledgeKey("layouts", sim, "demo-park"), TrackJson.Default.LayoutsDocument)!.Others.Count);

        static DemoTrack Square(float length, float radius) => new("Demo Park", length, [.. new[] { 0.1f, 0.35f, 0.6f, 0.85f }.Select(start => new Bend(start, MathF.Abs(radius) * MathF.PI / 2 * 1.2f, radius))]);

        TrackEvening Evening(DemoTrack track) => new(TrackEvening.Alone(DemoScript.Gtp) with { Sim = sim, Track = track }, shelf);

        // The road that is shown leads where the car really goes.
        static void AssertRoad(TrackEvening evening)
        {
            var off = Enumerable.Range(0, 100).Count(i =>
            {
                var ((x, y), (toX, toY)) = (evening.Truth.PointAt((i - 0.5f + 100) % 100 / 100f), evening.Truth.PointAt((i + 0.5f) / 100f));
                return MathF.Cos(evening.Race.Track.DirectionAt(i / 100f) - MathF.Atan2(toX - x, toY - y)) < 0.7f;
            });
            Assert.InRange(off, 0, 4);
        }
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void The_outline_is_closed_and_has_the_true_shape(Sim sim)
    {
        var evening = new TrackEvening(DemoScript.Dry with { Sim = sim, Field = [(DemoScript.Gtp, 3)], Player = 1, Formation = 10 });
        evening.RunLaps(1.2);
        var (shape, truth) = (evening.Race.Track.Outline, evening.Truth);
        Assert.Equal(400, shape.Count);
        var start = truth.PointAt(0);
        for (var i = 0; i < shape.Count; i++)
        {
            var (x, y) = truth.PointAt(i / 400f);
            Assert.InRange(MathF.Sqrt(MathF.Pow(shape[i].X - (x - start.X), 2) + MathF.Pow(shape[i].Y - (y - start.Y), 2)), 0, 8);
        }
        Assert.InRange(MathF.Sqrt((shape[399].X * shape[399].X) + (shape[399].Y * shape[399].Y)), 5, 25);
        // The first straight leads north, and behind the first corner the way goes east.
        Assert.Equal(0, MathF.Sin(evening.Race.Track.DirectionAt(0.02f)), 0.1f);
        Assert.Equal(1, MathF.Sin(evening.Race.Track.DirectionAt(0.12f)), 0.1f);
    }

    [Theory]
    [InlineData(Sim.IRacing, 20, 4)]
    [InlineData(Sim.IRacing, 2, 12)]
    [InlineData(Sim.LeMansUltimate, 20, 12)]
    public void The_pit_lane_begins_and_ends_where_the_cars_drive_in_and_out(Sim sim, double rate, double metres)
    {
        var script = new DemoScript { Sim = sim, Track = Small, Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3, 4)], Formation = 10, RaceSeconds = 260, FuelAtStart = 0.14f, Player = 1 };
        var evening = new TrackEvening(script, perSecond: rate);
        evening.Run(20);
        Assert.True(float.IsNaN(evening.Race.Track.PitEntry));
        evening.Run(240);
        Assert.Equal(0.955 * 2200, evening.Race.Track.PitEntry * 2200, metres);
        Assert.Equal(0.035 * 2200, evening.Race.Track.PitExit * 2200, metres);
    }

    [Fact]
    public void A_towed_car_and_a_single_wrong_flag_move_no_pit_line()
    {
        var stage = new LapsStage(3);
        stage.Phase = SessionPhase.Racing;
        stage.Run(8);
        stage.Stop(0, 0);
        stage.Run(1);
        var (entry, exit) = (stage.Race.Track.PitEntry, stage.Race.Track.PitExit);
        Assert.Equal(0.95f, entry, 0.002f);
        Assert.Equal(0.05f, exit, 0.002f);
        // Towed: it stands in its box from one moment to the next.
        var towed = stage.Cars[1];
        (towed.Distance, towed.Spot, towed.OnPitRoad, towed.Stands) = (Math.Floor(towed.Distance) + 1.02, TrackSpot.PitStall, true, true);
        stage.Run(1);
        // Online the flag of a car can come at any place.
        stage.Cars[2].OnPitRoad = true;
        stage.Run(1);
        stage.Cars[2].OnPitRoad = false;
        stage.Run(1);
        Assert.Equal((entry, exit), (stage.Race.Track.PitEntry, stage.Race.Track.PitExit));
    }

    /// <summary>They are typed by hand, and one number too many would shift all others: they count upwards from the first corner behind the line. Only where the line lies behind the first turn that comes last.</summary>
    [Fact]
    public void Every_list_of_a_circuit_counts_upwards()
    {
        using var text = new StreamReader(typeof(TrackTurns).Assembly.GetManifestResourceStream("TrackTurns.txt")!);
        var (rows, ids) = (0, new List<string>());
        while (text.ReadLine() is { } line)
        {
            if (line.StartsWith('#')) continue;
            rows++;
            Assert.Equal(2, line.Count(letter => letter == '|'));
            var (id, name) = (line.Split('|')[0].Split(',')[0].Trim(), line.Split('|')[1].Split(';')[0].Trim());
            ids.AddRange(line.Split('|')[0].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            var turns = id.Length > 0 ? TrackTurns.Of(Sim.IRacing, new TrackInfo { Key = $"iracing-{id}" }) : TrackTurns.Of(Sim.LeMansUltimate, new TrackInfo { Name = name });
            int[] numbers = [.. turns.Where(turn => turn.Number > 0).Select(turn => turn.Number)];
            Assert.True(numbers.Length > 2 && numbers.Zip(numbers.Skip(1)).All(pair => pair.Second >= pair.First || pair.Second == 1), line);
            Assert.True(numbers.Zip(numbers.Skip(1)).Count(pair => pair.Second < pair.First) == (numbers[^1] == 1 ? 1 : 0), line);
            // An important turn of every circuit is one that somebody has to see: without them the list would fit everywhere.
            Assert.True(turns.Count(turn => !turn.Easy) >= 4, line);
        }
        Assert.True(rows > 60);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    /// <summary>Drivers miss the number of a kink on the map although they never lift for it. It stands where the road turns most between its neighbours, and nowhere when the road is straight there.</summary>
    [Fact]
    public void A_turn_that_nobody_lifts_for_has_its_place_too()
    {
        const float metres = 5;
        KnownTurn[] turns = [new(1, true, false, "", 0), new(2, false, true, "", 1), new(3, true, false, "", 2), new(4, false, false, "", 3), new(5, true, false, "", 4), new(6, true, true, "", 5)];
        var curve = new float[1000];
        Bend(100, 20, 0.012f);
        Bend(300, 12, -0.0018f);
        Bend(500, 20, 0.012f);
        Bend(600, 20, -0.012f);
        Bend(700, 20, 0.012f);
        var bends = TrackCorners.Find(curve, metres).Where(bend => MathF.Abs(bend.Degrees) > 20).ToList();
        Assert.Equal(4, bends.Count);
        var kink = Assert.Single(TrackCorners.Kinks(curve, metres, bends, turns));
        Assert.Equal(2, kink.Turn.Number);
        Assert.InRange(kink.Bend.Tightest, 300, 312);
        Assert.False(kink.Bend.Left);

        void Bend(int from, int steps, float strength) => curve.AsSpan(from, steps).Fill(strength);
    }

    [Fact]
    public void Official_numbers_come_from_the_list_of_the_circuit_or_not_at_all()
    {
        // The long and the short way round Watkins Glen, as real cars drive it: metres, degrees.
        (float At, float Degrees)[] driven = [(338, -93), (703, -58), (933, 29), (1212, -17), (2298, -146), (2753, 143), (3267, -171), (3961, -121), (4285, 129), (4709, 78), (4983, -90)];
        var bends = driven.Select(bend => new RoadBend((int)((bend.At - 40) / 5), (int)(bend.At / 5), (int)((bend.At + 40) / 5), bend.Degrees)).ToArray();
        var known = TrackTurns.Of(Sim.IRacing, new TrackInfo { Key = "iracing-435" });
        Assert.Equal(Enumerable.Range(1, 11), TrackTurns.Fit(known, bends, 5).Select(turn => turn!.Value.Number));
        // One long corner that stands for two turns has the number of the first one, as who drives towards it says, and a small extra kink gets nothing.
        var (left, right) = (new KnownTurn(1, true, false, ""), new KnownTurn(2, false, false, ""));
        KnownTurn[] turns = [left, right, right with { Number = 3 }, left with { Number = 4, Easy = true }, right with { Number = 5 }];
        RoadBend[] four = [new(10, 15, 20, 90), new(40, 50, 70, -160), new(90, 92, 95, 9), new(200, 210, 220, -80)];
        Assert.Equal([1, 2, 4, 5], TrackTurns.Fit(turns, four, 5).Select(turn => turn?.Number));
        // A bend that hardly turns is not two turns that everybody knows.
        RoadBend[] five = [four[0], new(40, 50, 70, -100), new(90, 92, 95, -45), four[2] with { Tightest = 120, Start = 118, End = 122 }, four[3]];
        Assert.Equal([1, 2, 3, 4, 5], TrackTurns.Fit(turns, five, 5).Select(turn => turn?.Number));
        // Another track, or a corner that nobody has driven: no number rather than a wrong one.
        Assert.Empty(TrackTurns.Fit(turns, [four[0], four[3]], 5));
        Assert.Empty(TrackTurns.Fit(TrackTurns.Of(Sim.LeMansUltimate, new TrackInfo { Name = "Autodromo Nazionale Monza" }), bends, 5));
        Assert.Empty(TrackTurns.Of(Sim.IRacing, new TrackInfo { Key = "iracing-99999" }));
        Assert.Equal(19, TrackTurns.Of(Sim.LeMansUltimate, new TrackInfo { Name = "circuit de spa-francorchamps" }).Length);
    }

    /// <summary>He sees the numbers on the map, and the engineer means the same corners: that helps even where the drivers of a mod count otherwise.</summary>
    [Fact]
    public void A_track_on_no_list_has_its_corners_counted()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Track = Small });
        evening.RunLaps(4.1);
        var track = evening.Race.Track;
        Assert.Equal((true, 3, 3), (track.Ready, track.Corners.Count, evening.Info.Track.TurnCount));
        Assert.All(track.Corners, corner => Assert.Equal((corner.Number, PlaceKind.Turn, corner.Number), (corner.Official, track.PlaceAt(corner.Apex).Kind, track.PlaceAt(corner.Apex).Turn)));
    }

    /// <summary>The game counts fewer turns than we have found bends: then it means the largest ones.</summary>
    [Fact]
    public void Of_more_bends_than_the_game_counts_the_smallest_have_no_number()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Track = Small });
        evening.Info = evening.Info with { Track = evening.Info.Track with { TurnCount = 2 } };
        evening.RunLaps(3.1);
        var track = evening.Race.Track;
        var least = track.Corners.MinBy(corner => corner.Turn)!;
        Assert.Equal(track.Corners.Where(corner => corner != least).Select((_, i) => i + 1), track.Corners.Where(corner => corner != least).Select(corner => corner.Official));
        Assert.Equal(0, least.Official);
        // It lies behind one that has a number, or before the first.
        Assert.NotEqual(PlaceKind.Unknown, track.PlaceAt(least.Apex).Kind);
    }

    /// <summary>Some games count a kink more or less than everybody else: the numbers of the circuit are still the ones that people use. Only what he says himself counts more, and no number is there twice.</summary>
    [Fact]
    public void Where_the_game_counts_otherwise_than_the_circuit_the_numbers_of_the_circuit_stay()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp));
        evening.Info = evening.Info with { Track = evening.Info.Track with { TurnCount = 12 } };
        evening.RunLaps(3.1);
        var track = evening.Race.Track;
        Assert.Equal(Enumerable.Range(1, 11), track.Corners.Select(corner => corner.Official));
        track.Call(track.Corners[5].Apex, "7");
        Assert.Equal([1, 2, 3, 4, 5, 7, 0, 8, 9, 10, 11], track.Corners.Select(corner => corner.Official));
        Assert.Equal(track.Corners[5].Apex, track.PlaceOf(7).Fraction);
    }

    [Fact]
    public void A_place_belongs_to_its_corner_from_the_braking_point_and_a_loss_on_the_straight_to_the_corner_before()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp));
        evening.RunLaps(3.1);
        var track = evening.Race.Track;
        var (first, last) = (track.Corners[0], track.Corners[^1]);
        Assert.Same(first, track.CornerAt(first.BrakingStart + 0.001f));
        Assert.Null(track.CornerAt(first.BrakingStart - 0.002f));
        // Across the line it is still the last corner that costs.
        Assert.Same(last, track.CornerBefore(0.01f));
        Assert.Same(first, track.CornerBefore(first.Exit + 0.02f));
        Assert.Equal((PlaceKind.StraightAfterTurn, 11), (track.PlaceAt(0.01f).Kind, track.PlaceAt(0.01f).Turn));
        Assert.Equal(PlaceKind.Unknown, track.PlaceAt(float.NaN).Kind);
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void The_next_braking_and_the_calm_before_it_are_forecast_right(Sim sim)
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Sim = sim });
        var track = evening.Race.Track;
        evening.RunLaps(3.1);
        var asked = new List<(double At, float ToBraking, bool MayTalk)>();
        var (braking, checkedCalls, talked) = (false, 0, 0);
        evening.RunLaps(4.1, frame =>
        {
            var now = frame.Player.Brake > 0.1f;
            if (now && !braking)
            {
                foreach (var (at, forecast, mayTalk) in asked)
                {
                    // The flat-out corners in between do not count.
                    Assert.Equal(frame.SessionTime - at, forecast, 0.3 + (0.02 * forecast));
                    if (mayTalk) Assert.True(frame.SessionTime - at > 3 + 1.2, $"a call of three seconds would have ended {frame.SessionTime - at - 3:F1} s before braking");
                    checkedCalls++;
                }
                asked.Clear();
            }
            if (now) Assert.Equal(0, track.SecondsToBraking);
            else if (track.Zone == TrackZone.Straight) asked.Add((frame.SessionTime, track.SecondsToBraking, track.NextQuiet(3).StartsIn == 0));
            braking = now;
            if (track.NextQuiet(3) is not { StartsIn: 0 } calm) return;
            talked++;
            Assert.False(track.Busy);
            Assert.True(calm.Seconds >= 3);
        });
        Assert.True(checkedCalls > 500 && talked > 200, $"{checkedCalls} forecasts, {talked} moments to talk");
        Assert.InRange(track.NextQuiet(4).StartsIn, 0, 60);
        Assert.Equal(QuietStretch.Unknown, track.NextQuiet(60));
    }

    [Fact]
    public void In_the_pit_lane_and_without_a_driver_nothing_is_promised()
    {
        var shelf = new KeptKnowledge();
        var first = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp), shelf);
        first.RunLaps(3.1);
        first.Race.End();
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { FuelAtStart = 0.09f }, shelf);
        var (track, inLane) = (evening.Race.Track, 0);
        evening.RunLaps(2.5, frame =>
        {
            if (!frame.PlayerCar.OnPitRoad || track.Zone == TrackZone.Unknown) return;
            inLane++;
            Assert.Equal((TrackZone.PitLane, true, true), (track.Zone, float.IsNaN(track.SecondsToBraking), float.IsNaN(track.NextQuiet(2).StartsIn)));
        });
        Assert.True(inLane > 100);
        evening.Edit = frame => frame.Player.Driving = false;
        evening.Run(evening.Truth.Time + 1);
        Assert.Equal((TrackZone.Unknown, (byte)0, false, true, true), (track.Zone, track.Load, track.Busy, float.IsNaN(track.SecondsToBraking), float.IsNaN(track.SecondsSinceExit)));
        Assert.True(track.Ready);
    }

    [Fact]
    public void In_the_rain_the_lap_is_learned_again_and_the_dry_one_comes_back()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Weather = [new(0, 1, 0), new(230, 5, 0.5f)] });
        var track = evening.Race.Track;
        evening.Run(229);
        var (dry, corners) = (track.Pace!.Lap, track.Corners);
        evening.Run(232);
        // Nobody knows yet where he brakes in the rain. The dry lap still helps, with a second of caution.
        Assert.Null(track.Pace);
        Assert.InRange(track.SecondsToBraking, 0, 40);
        evening.Edit = frame => frame.Weather.Wetness = 1;
        evening.Run(evening.Truth.Time + 0.05);
        var asIfDry = track.SecondsToBraking;
        evening.Edit = null;
        evening.Run(evening.Truth.Time + 0.05);
        Assert.InRange(asIfDry - track.SecondsToBraking, 0.5f, 1.6f);
        evening.Run(760);
        Assert.InRange(track.Pace!.Lap / dry, 1.08f, 1.35f);
        Assert.Equal(corners.Select(corner => corner.Entry), track.Corners.Select(corner => corner.Entry));
        evening.Edit = frame => (frame.Weather.Wetness, frame.PlayerCar.Tyre) = (2, 'D');
        evening.Run(761);
        Assert.Equal(dry, track.Pace!.Lap);
    }

    [Fact]
    public void Holes_spins_and_laps_through_the_pits_teach_nothing()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp));
        var track = evening.Race.Track;
        // For a second of every lap nobody sits in the car.
        evening.Edit = frame => frame.Player.Driving = frame.PlayerCar.LapFraction is not (> 0.5f and < 0.52f);
        evening.RunLaps(3.1);
        Assert.Equal((false, 0, 0), (track.Ready, track.Corners.Count, track.Outline.Count));
        // In a spin the car turns where the road does not.
        evening.Edit = frame =>
        {
            if (frame.PlayerCar.LapFraction is > 0.3f and < 0.31f) (frame.Player.ForwardSpeed, frame.Player.SideSpeed, frame.Player.YawRate) = (10, frame.Player.Speed, 3);
        };
        evening.RunLaps(5.1);
        Assert.Equal((false, 0), (track.Ready, track.Corners.Count));
        evening.Edit = null;
        evening.RunLaps(8.1);
        AssertBends(track);
    }

    [Fact]
    public void A_corner_that_was_overshot_once_is_not_slow_for_ever()
    {
        // On the first clean lap he runs wide in the hairpin and crawls back: no game calls that lap slow, there is no other yet.
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp, new Plant(PlantKind.SlowPlace, 100, 190, 0, 0.48f, 0.005f, 12)));
        evening.RunLaps(3.1);
        var track = evening.Race.Track;
        var laps = evening.Race.Laps[0].All;
        Assert.True(track.Ready && laps[1].Time > laps[2].Time + 8 && laps[1].IsClean, $"{laps[1].Time:F1} and {laps[2].Time:F1} s");
        AssertBends(track);
        Assert.InRange(track.Corners[5].ApexSpeed, 15, 30);
        Assert.Equal(laps[2].Time, track.Pace!.Lap, 0.5f);
    }

    [Fact]
    public void The_lap_on_which_the_rain_begins_is_neither_dry_nor_wet()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Weather = [new(0, 1, 0), new(260, 3, 0.2f)] });
        var track = evening.Race.Track;
        evening.RunLaps(3.2);
        Assert.True((evening.Race.Laps[0].All[^1].Marks & LapMarks.TrackChanged) != 0);
        // Most of that lap was driven in the dry: nobody brakes like that in the rain.
        Assert.Null(track.Pace);
        evening.RunLaps(4.2);
        Assert.Equal(evening.Race.Laps[0].All[^1].Time, track.Pace!.Lap, 0.3f);
    }

    [Fact]
    public void A_car_that_is_put_down_elsewhere_has_been_moved_also_when_it_stands_there()
    {
        var trace = new TrackTrace();
        var time = 0.0;
        void Stand(float place, int readings)
        {
            for (var i = 0; i < readings; i++) trace.Add(new TraceSample { Time = time += 1 / 60.0, Place = place }, 4000);
        }
        Stand(0.3f, 100);
        Stand(0.8f, 100);
        Assert.Equal(4, trace.Count);
        Assert.Equal([true, false, true, false], Enumerable.Range(0, 4).Select(i => trace[i].Is(TraceMarks.Gap)));
        Assert.Equal((0.8f, time), (trace.Last.Place, trace.Last.Time));
    }

    [Fact]
    public void Where_the_clock_starts_behind_the_line_the_car_seems_to_wait_and_the_lap_still_counts()
    {
        var evening = new TrackEvening(TrackEvening.Alone(DemoScript.Gtp) with { Sim = Sim.LeMansUltimate }, perSecond: 50);
        // For twenty metres behind the line LMU's reader leaves the player at the end of the lap. Elsewhere it moves him on between two measurements.
        evening.Edit = frame =>
        {
            var place = (float)(evening.Truth.Distance(0) - Math.Floor(evening.Truth.Distance(0)));
            (frame.PlayerCar.LapFraction, frame.PlayerCar.SeenAt) = (place < 20 / Metres ? MathF.BitDecrement(1) : place, frame.SessionTime);
        };
        evening.RunLaps(3.1);
        AssertBends(evening.Race.Track);
        Assert.Equal(evening.Race.Laps[0].All[^1].Time, evening.Race.Track.Pace!.Lap, 0.3f);
        Assert.InRange(evening.Race.Track.Pace.SpeedAt(0.001f), 60, 90);
    }

    [Fact]
    public void The_load_rises_at_once_and_falls_after_a_moment()
    {
        var stage = new LapsStage(1) { Step = 0.02 };
        stage.Phase = SessionPhase.Racing;
        var track = stage.Race.Track;
        void Drive(float throttle, float brake, float yaw, double seconds)
        {
            stage.Cockpit = player => (player.Speed, player.Throttle, player.Brake, player.YawRate, player.Steering) = (60, throttle, brake, yaw, 0);
            stage.Run(seconds);
        }
        Drive(1, 0, 0, 8);
        Assert.Equal(((byte)0, TrackZone.Straight, false), (track.Load, track.Zone, track.Busy));
        Assert.True(track.SecondsSinceExit > 1.5f);
        Drive(0.5f, 0, 0, 0.02);
        Assert.Equal((2, true, true), (track.Load, track.Busy, float.IsNaN(track.SecondsSinceExit)));
        Drive(0, 0.4f, 0, 0.02);
        Assert.Equal((3, TrackZone.Braking), (track.Load, track.Zone));
        Drive(1, 0, 0, 0.2);
        Assert.Equal(3, track.Load);
        Drive(1, 0, 0, 0.2);
        Assert.Equal(0, track.Load);
        // Since the driver had his foot down again, not since the load fell.
        Assert.Equal(0.4f, track.SecondsSinceExit, 0.05f);
        // A bend of half the hardest force is taken flat out without much work, a hard one is not.
        Drive(1, 0, 0.125f, 1);
        Assert.Equal(1, track.Load);
        Assert.False(track.Busy);
        Drive(1, 0, 0.25f, 1);
        Assert.Equal((2, TrackZone.Corner), (track.Load, track.Zone));
    }

    /// <summary>Speed at every step of the demo lap: as fast as the grip allows in the bends, hard on the brakes before them, and as fast as watts per kilogram and air allow behind them.</summary>
    private static float[] Drive(float power, float drag)
    {
        var steps = TrackLap.StepsFor(Metres);
        var speed = Enumerable.Range(0, steps).Select(step => MathF.Sqrt(25 / MathF.Max(MathF.Abs(DemoTrack.Default.At(DemoTrack.Default.Curve, step / (float)steps)), 1e-3f))).ToArray();
        for (var i = 2 * steps; i > 0; i--) speed[(i - 1) % steps] = Math.Min(speed[(i - 1) % steps], MathF.Sqrt(MathF.Pow(speed[i % steps], 2) + (2 * 20 * Metres / steps)));
        for (var i = 0; i < 2 * steps; i++)
        {
            var before = speed[i % steps];
            speed[(i + 1) % steps] = Math.Min(speed[(i + 1) % steps], MathF.Sqrt((before * before) + (2 * ((power / before) - (drag * before * before)) * Metres / steps)));
        }
        return speed;
    }

    [Theory]
    [InlineData(360, 4.6e-4f)]
    [InlineData(220, 6e-4f)]
    public void Missing_speed_costs_what_a_car_with_more_drag_really_loses(float power, float drag)
    {
        // Two prototypes as measured on real laps, and the same ones with a dent that the air feels.
        var (sound, hurt) = (Drive(power, drag), Drive(power, drag * 1.06f));
        var (steps, metres) = (sound.Length, Metres / sound.Length);
        var work = sound.Select((speed, i) => sound[(i + 1) % steps] > speed ? (byte)0 : TrackLap.Lifting).ToArray();
        var pace = new TrackPace(new TrackLap(metres, [.. sound.Select(speed => metres / speed)], work), []);
        // Forty metres before the end of the longest straight, where the damage check looks.
        var end = Array.IndexOf(sound, sound.Max()) - (int)(40 / metres);
        var truth = (hurt.Sum(speed => metres / speed) - sound.Sum(speed => metres / speed)) / (sound[end] - hurt[end]);
        Assert.InRange(pace.CostOfSpeed(end / (float)steps) / truth, 0.85f, 1.15f);
        Assert.True(float.IsNaN(pace.CostOfSpeed(Array.IndexOf(sound, sound.Min()) / (float)steps)));
    }

    [Fact]
    public void On_the_grid_with_the_foot_on_the_brake_the_driver_has_time()
    {
        var stage = new LapsStage(1) { Step = 0.02 };
        stage.Cars[0].Stands = true;
        stage.Cockpit = player => (player.Speed, player.Throttle, player.Brake, player.YawRate, player.Steering, player.AbsActive) = (0, 0, 1, 0, 0, false);
        stage.Run(8);
        Assert.Equal(((byte)0, TrackZone.Straight, true), (stage.Race.Track.Load, stage.Race.Track.Zone, float.IsNaN(stage.Race.Track.SecondsToBraking)));
    }

    [Fact]
    public void When_the_winner_is_home_the_driver_still_races_to_the_line()
    {
        var stage = LapsStage.Started(2);
        stage.Cockpit = player => (player.Speed, player.Throttle, player.Brake, player.YawRate, player.Steering) = (30, 0.4f, 0, 0, 0);
        stage.RunTo(2.5);
        Assert.True(stage.Race.Track.Busy);
        (stage.Phase, stage.Cars[1].Outcome) = (SessionPhase.Checkered, CarOutcome.Finished);
        stage.Run(2);
        Assert.True(stage.Race.Track.Busy);
        stage.RunTo(3.05);
        Assert.False(stage.Race.Track.Busy);
    }

    [Fact]
    public void Behind_the_safety_car_half_throttle_is_no_work()
    {
        var stage = new LapsStage(1) { Step = 0.02 };
        stage.Phase = SessionPhase.Racing;
        stage.Cockpit = player => (player.Speed, player.Throttle, player.Brake, player.YawRate, player.Steering) = (30, 0.4f, 0, 0, 0);
        stage.Run(8);
        Assert.True(stage.Race.Track.Busy);
        stage.Flags = TrackFlags.Caution;
        stage.Run(1);
        Assert.False(stage.Race.Track.Busy);
    }
}
