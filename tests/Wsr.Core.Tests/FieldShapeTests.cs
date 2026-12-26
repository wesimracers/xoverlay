using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>
/// "The widget map distorce" and "map should have corners numbers": he stood in his box in LMU, and only the others drove. They draw the road, each on a line of its own, their
/// places shake, and one of them comes through the pit lane on every lap.
/// </summary>
public sealed class FieldShapeTests
{
    private const float Metres = 5423;

    private sealed class Evening
    {
        private const int Pits = 4;
        private readonly Random _random = new(7);
        private readonly double[] _shown = [.. Enumerable.Repeat(double.NaN, Frame.MaxCars)];
        private readonly (float X, float Z)[] _at = new (float, float)[Frame.MaxCars];
        private readonly float _noise;

        /// <param name="isListed">Its corners have numbers that everybody knows. Otherwise it is the same road under a name that is on no list.</param>
        /// <param name="noise">Metres.</param>
        public Evening(bool isListed = true, int cars = 9, float noise = 0.3f, Knowledge.IKnowledge? knowledge = null)
        {
            _noise = noise;
            Laps = new TrackEvening(DemoScript.Dry with { Sim = Sim.LeMansUltimate, Field = [(DemoScript.Gtp, cars)], Player = 0, Formation = 5 }, knowledge);
            if (!isListed) Laps.Info = Laps.Info with { Track = Laps.Info.Track with { Key = "lmu-nobody", Name = "Nobody's Ring", Layout = "", TurnCount = 0 } };
            Laps.Edit = Show;
        }

        public TrackEvening Laps { get; }
        public TrackModel Track => Laps.Race.Track;
        /// <summary>He has left his box.</summary>
        public bool Drives { get; set; }
        /// <summary>It is a practice: at first everybody comes out of the pit lane.</summary>
        public bool IsPractice { get; init; }
        /// <summary>What his own car does otherwise than the road.</summary>
        public Action<PlayerSample, float>? Drive { get; init; }

        private void Show(Frame frame)
        {
            Drive?.Invoke(frame.Player, frame.Cars[0].LapFraction);
            for (var car = 0; car < frame.CarCount; car++)
            {
                ref var sample = ref frame.Cars[car];
                if (car == 0 && !Drives)
                {
                    (sample.Spot, sample.OnPitRoad, sample.Speed, sample.LapFraction, frame.Player.Speed, frame.Player.Driving) = (TrackSpot.PitStall, true, 0, 0.985f, 0, false);
                    (sample.X, sample.Z) = Beside(0.985f, 35);
                    continue;
                }
                var place = sample.LapFraction;
                // The way into the pit lane leaves the road long before the game says that he is in it.
                var away = car != Pits && !(IsPractice && sample.LapsCompleted < 1 && place < 0.5f) ? 0 : place > 0.5f ? Math.Clamp((place - 0.93f) / 0.03f, 0, 1) : 1 - Math.Clamp((place - 0.03f) / 0.03f, 0, 1);
                if (_shown[car] != sample.SeenAt)
                {
                    var (x, z) = Beside(place, (away * 35) + (car % 7) - 3);
                    (_shown[car], _at[car]) = (sample.SeenAt, (x + Shake(), z + Shake()));
                }
                (sample.X, sample.Z) = _at[car];
                sample.OnPitRoad |= away >= 1;
            }
        }

        private float Shake() => ((_random.NextSingle() * 2) - 1) * _noise;

        /// <summary>So many metres to the right of the middle of the road.</summary>
        private (float X, float Y) Beside(float place, float metres)
        {
            var ((x0, y0), (x1, y1), (x, y)) = (Laps.Truth.PointAt(LapPlace.Within(place - 0.002f)), Laps.Truth.PointAt(LapPlace.Within(place + 0.002f)), Laps.Truth.PointAt(LapPlace.Within(place)));
            var length = MathF.Sqrt(((x1 - x0) * (x1 - x0)) + ((y1 - y0) * (y1 - y0)));
            return (x + ((y1 - y0) / length * metres), y - ((x1 - x0) / length * metres));
        }

        /// <summary>Metres between the road that was found and the real one, and the largest change of its direction from one point to the next, in degrees, that the real one has not.</summary>
        public (float Farthest, float Sharpest) Errors()
        {
            var (found, count) = (Track.Outline, Track.Outline.Count);
            var real = Enumerable.Range(0, count).Select(i => Laps.Truth.PointAt(i / (float)count)).ToArray();
            var (x, y) = (found.Average(point => point.X) - real.Average(point => point.X), found.Average(point => point.Y) - real.Average(point => point.Y));
            var farthest = found.Zip(real, (one, other) => MathF.Sqrt(MathF.Pow(one.X - x - other.X, 2) + MathF.Pow(one.Y - y - other.Y, 2))).Max();
            var sharpest = Enumerable.Range(0, count).Max(i => MathF.Abs(Turn(k => (found[k].X, found[k].Y), i) - Turn(k => real[k], i)));
            return (farthest, sharpest);

            float Turn(Func<int, (float X, float Y)> at, int i)
            {
                var (before, here, after) = (at((i + count - 1) % count), at(i), at((i + 1) % count));
                return float.RadiansToDegrees(MathF.IEEERemainder(MathF.Atan2(after.Y - here.Y, after.X - here.X) - MathF.Atan2(here.Y - before.Y, here.X - before.X), MathF.Tau));
            }
        }
    }

    /// <summary>Every joint of the road is one that the real one has too, also where cars leave it for the pit lane and come back.</summary>
    [Theory]
    [InlineData(2, 0.3f, false)]
    [InlineData(6, 0.3f, false)]
    [InlineData(6, 0.3f, true)]
    [InlineData(30, 0.3f, false)]
    [InlineData(30, 0.3f, true)]
    [InlineData(9, 0.8f, false)]
    public void The_road_that_others_draw_is_smooth(int cars, float noise, bool isPractice)
    {
        var evening = new Evening(cars: cars, noise: noise) { IsPractice = isPractice };
        for (var time = 120; time < 600; time += 30)
        {
            // From here on everybody has been round once, and past the place where he came out of the pit lane.
            evening.Laps.Run(time);
            var (farthest, sharpest) = evening.Errors();
            // One car alone draws its own line, and that lies some metres beside the middle of the road.
            Assert.InRange(farthest, 0, cars == 2 ? 3.6f : 2.6f);
            Assert.InRange(sharpest, 0, 4);
        }
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(9, true)]
    [InlineData(2, false)]
    [InlineData(9, false)]
    public void From_the_first_lap_of_anybody_every_corner_has_its_number(int cars, bool isListed)
    {
        var evening = new Evening(isListed, cars);
        var (track, truth) = (evening.Track, evening.Laps.Truth);
        while (track.Turns.Count == 0 && truth.Time < 400) evening.Laps.Run(truth.Time + 1);
        // One round for the car that leads, and a look at the road every two seconds.
        Assert.InRange(Enumerable.Range(1, cars - 1).Max(truth.Distance), 1, 1.12);
        Assert.False(track.Ready);
        AssertNumbers(track);
        // He asks where something is, and hears the number that stands on his map.
        var third = DemoTrack.Default.Bends[2];
        Assert.Equal((PlaceKind.Turn, 3), (track.PlaceAt(third.Start + 0.01f).Kind, track.PlaceAt(third.Start + 0.01f).Turn));
        Assert.Equal(Enumerable.Range(1, 11), On(evening).Select(number => int.Parse(number.Text)).Order());
    }

    private static void AssertNumbers(TrackModel track)
    {
        var bends = DemoTrack.Default.Bends;
        Assert.Equal(Enumerable.Range(1, bends.Count), track.Turns.Select(corner => corner.Official));
        foreach (var (corner, bend) in track.Turns.Zip(bends))
        {
            Assert.Equal(bend.Radius > 0, corner.Left);
            Assert.InRange(corner.Apex * Metres, (bend.Start * Metres) - 20, (bend.Start * Metres) + bend.Length + 20);
        }
    }

    private readonly MapOverlay _map = new();

    /// <summary>The numbers on his map.</summary>
    private List<(string Text, Box Box)> On(Evening evening)
    {
        var context = new OverlayContext(evening.Laps.Race);
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var style = new OverlayStyle(_map.Spec, new OverlaySettings { Options = { ["rivals"] = "off" } }, new LookSettings(), evening.Laps.Info, fonts, 15);
        var list = new DisplayList();
        list.Begin(384, 272, style.Background);
        _map.Compose(context, style, list);
        return [.. list.Commands[..list.Still].ToArray().Where(command => command.Kind == DrawKind.Text).Select(command => (list.TextOf(command).ToString(), command.Box))];
    }

    /// <summary>The others go on drawing, then he leaves his box, and after two laps the corners come from his own driving. A right number stays right, and nothing on the map walks about.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_he_drives_himself_the_numbers_stay_where_they_are(bool isListed)
    {
        var evening = new Evening(isListed);
        evening.Laps.Run(130);
        var (first, changes) = (On(evening), 0);
        var last = first;
        for (var time = 130; time < 900; time += 2)
        {
            evening.Drives = time > 400;
            evening.Laps.Run(time);
            AssertNumbers(evening.Track);
            var now = On(evening);
            if (!now.SequenceEqual(last)) changes++;
            last = now;
            foreach (var (one, other) in first.Zip(now)) Assert.True(one.Text == other.Text && Math.Abs(one.Box.X - other.Box.X) < 6 && Math.Abs(one.Box.Y - other.Box.Y) < 6, $"{time}: {one} and {other}");
        }
        Assert.True(evening.Track.Ready);
        Assert.InRange(changes, 0, 2);
    }

    /// <summary>
    /// The list of the circuit fitted to the road that the others had drawn, and not to his first lap at Fuji, on which one long bend was two: all numbers changed at the line, and changed back after his next lap.
    /// Here he swerves in the same place in his first laps, as if there was a chicane that nobody else drives.
    /// </summary>
    [Fact]
    public void A_lap_on_which_the_list_does_not_fit_changes_no_number()
    {
        var evening = new Evening { Drive = (player, place) => player.YawRate += player.Speed * (place is > 0.26f and < 0.27f ? 0.03f : place is > 0.28f and < 0.29f ? -0.03f : place is > 0.30f and < 0.31f ? 0.03f : 0) };
        evening.Laps.Run(130);
        evening.Drives = true;
        for (var time = 130; time < 700; time += 2)
        {
            evening.Laps.Run(time);
            AssertNumbers(evening.Track);
        }
        Assert.True(evening.Track.Ready);
    }

    /// <summary>On a track that is on no list his own lap showed two corners where the road of the others had one. From there on every number was one higher, on the map and in the ear.</summary>
    [Fact]
    public void One_bend_that_becomes_two_shifts_no_number_behind_it()
    {
        var bend = DemoTrack.Default.Bends[4];
        var middle = bend.Start + (bend.Length / 2 / Metres);
        // In the middle of the fifth turn he goes nearly straight on.
        var evening = new Evening(isListed: false) { Drive = (player, place) => player.YawRate *= Math.Abs(place - middle) * Metres < 15 ? 0.05f : 1 };
        evening.Laps.Run(130);
        AssertNumbers(evening.Track);
        evening.Drives = true;
        evening.Laps.Run(700);
        Assert.True(evening.Track.Ready);
        Assert.Equal([1, 2, 3, 4, 5, 5, 6, 7, 8, 9, 10, 11], evening.Track.Corners.Select(corner => corner.Official));
        Assert.Equal(Enumerable.Range(1, 11), On(evening).Select(number => int.Parse(number.Text)).Order());
    }

    /// <summary>In iRacing the road comes from his own laps, and with each of them it is known a little better. As long as nobody would see a difference the picture stays as it is.</summary>
    [Fact]
    public void From_lap_to_lap_of_his_own_the_map_stays_as_it_is()
    {
        var evening = new TrackEvening(DemoScript.Dry with { Field = [(DemoScript.Gtp, 1)], Player = 0, Formation = 10, Noise = 0.02f });
        var (context, fonts) = (new OverlayContext(evening.Race), new FontSet([new BuiltInFonts()], BuiltInFonts.Family));
        var style = new OverlayStyle(_map.Spec, new OverlaySettings(), new LookSettings(), evening.Info, fonts, 15);
        ulong last = 0;
        var changes = new List<double>();
        for (var laps = 1.1; laps < 9; laps += 0.05)
        {
            evening.RunLaps(laps);
            var list = new DisplayList();
            list.Begin(384, 272, style.Background);
            _map.Compose(context, style, list);
            if (list.StillHash != last) changes.Add(laps);
            last = list.StillHash;
        }
        Assert.InRange(Assert.Single(changes), 1, 1.2);
    }
}
