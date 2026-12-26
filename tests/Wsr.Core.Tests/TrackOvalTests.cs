using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>Turns that need rules of their own: the ends of an oval, banking that is part of a road course, and hairpins.</summary>
public sealed class TrackOvalTests
{
    /// <summary>Pieces of road: metres, and the radius, 0 for a straight.</summary>
    private static float[] Curve(float step, params (float Metres, float Radius)[] pieces)
    {
        var steps = (int)(pieces.Sum(piece => piece.Metres) / step);
        var (curve, piece, until) = (new float[steps], 0, pieces[0].Metres);
        for (var i = 0; i < steps; i++)
        {
            while (i * step >= until) until += pieces[++piece].Metres;
            curve[i] = pieces[piece].Radius == 0 ? 0 : 1 / pieces[piece].Radius;
        }
        return curve;
    }

    /// <summary>
    /// He raced at Charlotte, and the map said 1, 2, 3 and 4 at places where nobody has them: the even ends of an oval are one bend for us, or ten. The answers are what everybody says there.
    /// </summary>
    [Fact]
    public void The_turns_of_an_oval_have_the_numbers_that_everybody_uses()
    {
        const float half = MathF.PI, quarter = MathF.PI / 2;
        // Half a mile: two straights and two half circles.
        AssertTurns([(120, 0), (half * 60, 60), (240, 0), (half * 60, 60), (120, 0)], (150, 1), (270, 2), (580, 3), (700, 4));
        // The same to the right.
        AssertTurns([(120, 0), (half * 60, -60), (240, 0), (half * 60, -60), (120, 0)], (150, 1), (270, 2), (580, 3), (700, 4));
        // A kink in the front straight, right on the line, is no turn. The ends are banked: nearly straight and round in turn.
        AssertTurns([(60, 340), (300, 0), (150, 260), (60, 420), (150, 230), (60, 420), (190, 250), (600, 0), (150, 260), (60, 420), (150, 230), (60, 420), (190, 250), (300, 0), (60, 340)], (430, 1), (900, 2), (1650, 3), (2150, 4));
        // Four corners with short straights between them.
        AssertTurns([(500, 0), (quarter * 250, 250), (200, 0), (quarter * 250, 250), (1000, 0), (quarter * 250, 250), (200, 0), (quarter * 250, 250), (500, 0)], (700, 1), (1300, 2), (2700, 3), (3200, 4));
        // The line is close behind the last turn, and a bend comes before the first one.
        AssertTurns([(40, 0), (100, 180), (200, 0), (quarter * 100, 100), (quarter * 130, 130), (350, 0), (half * 110, 110), (30, 0)], (400, 1), (620, 2), (1150, 3), (1340, 4), leaves: 32);

        // A triangle, for the game as well. For everybody else it has three corners too, and nothing is made up on a road course.
        var three = Curve(5, (300, 0), (270, 140), (700, 0), (200, 140), (600, 0), (410, 200), (300, 0));
        Assert.Equal(3, TrackCorners.Oval(three, 5, TrackCorners.Find(three, 5), 3)!.Count);
        var park = new DemoTrack("Park", 2000, new Bend(0.1f, 200, 60), new Bend(0.4f, 60, -60), new Bend(0.6f, 260, 60)).Curve;
        Assert.Null(TrackCorners.Oval(park, 1, TrackCorners.Find(park, 1), 0));
        // A lap of which nobody knows the direction.
        var nothing = new float[400];
        Array.Fill(nothing, float.NaN);
        Assert.Null(TrackCorners.Oval(nothing, 5, [], 0));

        static void AssertTurns((float Metres, float Radius)[] pieces, (float Metres, int Turn) one, (float, int) two, (float, int) three, (float, int) four, float leaves = 0)
        {
            const float step = 5;
            var curve = Curve(step, pieces);
            // What is missing to the whole way round is spread over the lap, as on a road that was measured.
            var rest = ((MathF.Sign(curve.Sum()) * MathF.Tau) - (curve.Sum() * step)) / curve.Length / step;
            for (var i = 0; i < curve.Length; i++) curve[i] += rest;
            var turns = TrackCorners.Oval(curve, step, TrackCorners.Find(curve, step), 4)!;
            Assert.Equal(4, turns.Count);
            foreach (var (metres, turn) in new[] { one, two, three, four })
                Assert.Equal(turn, 1 + Enumerable.Range(0, 4).MinBy(i => Math.Max(0, Math.Max(turns[i].Start - (metres / step), (metres / step) - turns[i].End))));
            // They follow one another, and no metre belongs to two.
            foreach (var (before, next) in turns.Zip(turns.Skip(1))) Assert.True(before.End <= next.Start + 1 && before.Tightest < next.Start && next.Start < next.Tightest, $"{before} and {next}");
            Assert.InRange(Math.Abs(turns.Sum(turn => turn.Degrees)), 290 - leaves, 361);
        }
    }

    private static DemoScript Alone(Sim sim) => TrackEvening.Alone(DemoScript.Gt3) with { Sim = sim, Track = new DemoTrack("Little Oval", 1500, new Bend(0.13f, 350, 105), new Bend(0.62f, 350, 105)) };

    [Theory]
    [InlineData(Sim.IRacing, 4)]
    [InlineData(Sim.IRacing, 2)]
    [InlineData(Sim.LeMansUltimate, 0)]
    public void On_an_oval_he_sees_four_turns_from_his_first_lap_on(Sim sim, int count)
    {
        var evening = new TrackEvening(Alone(sim));
        // For some ovals the game says two.
        evening.Info = evening.Info with { Track = evening.Info.Track with { TurnCount = count, IsOval = sim == Sim.IRacing } };
        foreach (var laps in new[] { 2.2, 5.2 })
        {
            evening.RunLaps(laps);
            var track = evening.Race.Track;
            Assert.Equal([1, 2, 3, 4], track.Corners.Select(corner => corner.Official));
            Assert.Equal([1, 2, 3, 4], new[] { 0.16f, 0.33f, 0.65f, 0.82f }.Select(place => track.PlaceAt(place).Turn));
        }
    }

    /// <summary>He has driven there before, with a version that found two bends. They were kept as certain, and more laps would never have changed them.</summary>
    [Fact]
    public void An_oval_from_an_earlier_version_gets_its_four_turns()
    {
        var shelf = new KeptKnowledge();
        var first = new TrackEvening(Alone(Sim.IRacing), shelf);
        first.RunLaps(6.2);
        first.Race.End();
        var key = new KnowledgeKey("track", Sim.IRacing, first.Info.Track.Key);
        var known = shelf.Load(key, TrackJson.Default.TrackDocument)!;
        Assert.Equal((4, 5), (known.Corners.Count, known.Laps));
        var (one, two) = (known.Corners[0], known.Corners[2]);
        shelf.Save(key, known with { Corners = [one with { End = known.Corners[1].End, Exit = known.Corners[1].Exit, Degrees = 178 }, two with { End = known.Corners[3].End, Exit = known.Corners[3].Exit, Degrees = 178 }] }, TrackJson.Default.TrackDocument);
        var next = new TrackEvening(Alone(Sim.IRacing), shelf);
        next.Run(12);
        Assert.Equal([1, 2, 3, 4], next.Race.Track.Turns.Select(corner => corner.Official));
        next.RunLaps(4.2);
        Assert.True(next.Race.Track.Ready);
        Assert.Equal([1, 2, 3, 4], next.Race.Track.Corners.Select(corner => corner.Official));
        next.Race.End();
        Assert.Equal(4, shelf.Load(key, TrackJson.Default.TrackDocument)!.Corners.Count);
    }

    /// <summary>
    /// The others had drawn Sebring, with a point every fifteen metres. The hairpin there turned right by 195 degrees for us and then left by 151, so nothing of the list was in its place until he had driven himself.
    /// </summary>
    [Theory]
    [InlineData(7)]
    [InlineData(12)]
    [InlineData(20)]
    public void A_tight_hairpin_turns_to_one_side_only(float radius)
    {
        const float straight = 2500;
        var length = (2 * straight) + (2 * MathF.PI * radius);
        TrackPoint[] shape = [.. Enumerable.Range(0, TrackOutline.Points).Select(i => (i * length / TrackOutline.Points) + 700).Select(way => way % length).Select(way =>
        {
            var half = way >= length / 2 ? -1 : 1;
            var on = way % (length / 2);
            var angle = on < straight ? 0 : (on - straight) / radius;
            return new TrackPoint(half * (on < straight ? -radius : -radius * MathF.Cos(angle)), half * ((on < straight ? on : straight + (radius * MathF.Sin(angle))) - (straight / 2)));
        })];
        var curve = TrackCorners.CurveOf(shape, length);
        var bends = TrackCorners.Find(curve, length / TrackLap.StepsFor(length));
        Assert.Equal(2, bends.Count);
        Assert.All(bends, bend => Assert.InRange(bend.Degrees, -200, -165));
    }

    // ---- the list of the circuit ----

    private static KnownTurn[] List(string turns) => [.. turns.Split(' ').Select((turn, i) => new KnownTurn(int.Parse(turn.TrimEnd('L', 'R', '~')), turn.Contains('L'), turn.EndsWith('~'), "", i))];

    private static RoadBend[] Bends(params (float Metres, float Degrees)[] bends) => [.. bends.Select(bend => new RoadBend((int)((bend.Metres - 30) / 5), (int)(bend.Metres / 5), (int)((bend.Metres + 30) / 5), bend.Degrees))];

    /// <summary>
    /// On the banking of Daytona the car turns so evenly that every end is five mild bends. The list fitted the shape of the road and not his own laps: after the first of them turn five was turn four on the map
    /// and in the ear.
    /// </summary>
    [Fact]
    public void A_banked_end_in_many_mild_pieces_is_one_turn()
    {
        var turns = List("1L 2R 3L 4R 5L 6R 7L 8L");
        var bends = Bends((500, 150), (700, -80), (900, 90), (1200, -170), (1700, 15), (1790, 25), (1990, 21), (2130, 36), (2230, 25), (3000, -60), (3100, 60), (3500, 20), (3580, 16), (3670, 31), (3930, 24), (4020, 21));
        Assert.Equal([1, 2, 3, 4, 5, 5, 5, 5, 5, 6, 7, 8, 8, 8, 8, 8], TrackTurns.Fit(turns, bends, 5).Select(turn => turn?.Number));
        // Five real corners are never one.
        Assert.Empty(TrackTurns.Fit(List("1L 2R 3L 4R"), Bends((500, 150), (700, -80), (900, 90), (1000, 90), (1100, 90), (1200, 90), (1300, 90), (1500, -170)), 5));
    }

    /// <summary>At Fuji and in Portugal two bends had the number of the first turn, and the second number was nowhere on the map.</summary>
    [Fact]
    public void The_second_of_two_bends_has_the_next_number_when_that_would_be_missing()
    {
        var turns = List("1R 2L 3L~ 4R 5L~ 6R");
        Assert.Equal([1, 2, 3, 4, 6], TrackTurns.Fit(turns, Bends((500, -90), (900, 68), (1000, 82), (1500, -90), (2500, -90)), 5).Select(turn => turn?.Number));
        // One bend for both keeps the number of the first, and a missing one to the other side takes nothing away.
        Assert.Equal([1, 2, 4, 6], TrackTurns.Fit(turns, Bends((500, -90), (900, 150), (1500, -90), (2500, -90)), 5).Select(turn => turn?.Number));
        Assert.Equal([1, 2, 3, 4, 4, 6], TrackTurns.Fit(turns, Bends((500, -90), (900, 68), (1000, 40), (1500, -90), (1600, -40), (2500, -90)), 5).Select(turn => turn?.Number));
    }
}
