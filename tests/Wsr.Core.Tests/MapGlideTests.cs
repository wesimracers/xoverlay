using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>"The movements on the map should be smooth not like now": every picture of a moving map is looked at, one after the other.</summary>
public sealed class MapGlideTests
{
    private const double Picture = 1 / 30.0;
    /// <summary>Metres in a second.</summary>
    private const float Fastest = 130;

    /// <summary>
    /// Four cars whose true places are known at every moment: they brake and speed up between 30 and 80 metres per second. The game measures them now and then, all at once, as LMU does.
    /// </summary>
    private sealed class Cars
    {
        private const float Mean = 55, More = 25, Every = 9;
        private readonly Random _random = new(4);
        private readonly CarSample[] _measured = new CarSample[Frame.MaxCars];
        private readonly CarGlide _glide = new();
        private double _nextAt;
        private int _pictures;

        /// <param name="frames">How often the game shows a frame.</param>
        public Cars(double frames = 60, int cars = 4)
        {
            Stage = new ViewsStage(0, DemoScript.Dry with { Sim = Sim.LeMansUltimate, Field = [(DemoScript.Gt3, cars)], Player = 0 }, frames);
            Stage.Edit = Measure;
            Frames = frames;
        }

        public ViewsStage Stage { get; }
        public double Frames { get; }
        /// <summary>Seconds between two measurements and how much that shakes, and metres by which a measurement is wrong.</summary>
        public double Between { get; set; } = 0.2;
        public double Late { get; set; }
        public float Noise { get; set; }
        /// <summary>Metres that are added to the truth of a car, or the place that the game shows in its stead.</summary>
        public float[] Moved { get; } = new float[Frame.MaxCars];
        public float?[] Shows { get; } = new float?[Frame.MaxCars];
        /// <summary>Car 1 is not in the world. Nobody looks at the map. The own car is measured in every frame.</summary>
        public bool Loses { get; set; }
        public bool Pause { get; set; }
        public bool OwnIsFresh { get; set; }
        public double Now => _pictures * Picture;

        public double Truth(int car, double time) => Moved[car] + (car * 600) + (Mean * time) - (More * Every / Math.Tau * (Math.Cos((Math.Tau * time / Every) + car) - Math.Cos(car)));

        public double Speed(int car, double time) => Mean + (More * Math.Sin((Math.Tau * time / Every) + car));

        /// <summary>Where it is shown, in metres.</summary>
        public double Shown(int car) => _glide[car] * Length;

        public float Length => Stage.Race.Track.AboutLength;

        /// <summary>One picture after the other. What is asked for comes with the time of the picture.</summary>
        public void Watch(double until, Action each)
        {
            for (; Now < until; _pictures++)
            {
                // The simulator adds up its steps: half of one is on the safe side.
                Stage.Run((Math.Floor((Now + 0.0001) * Frames) - 0.5) / Frames);
                if (!Pause) Follow(Now);
                each();
            }
        }

        public void Follow(double now) => _glide.Follow(Stage.Race, now);

        private void Measure(Frame frame)
        {
            var now = frame.SessionTime = frame.Clock = Math.Round(frame.SessionTime * Frames) / Frames;
            if (now >= _nextAt - 0.0001)
            {
                _nextAt = now + Between + (_random.NextDouble() * Late);
                for (var car = 0; car < frame.CarCount; car++) Look(frame, car, now);
            }
            if (OwnIsFresh) Look(frame, 0, now);
            for (var car = 0; car < frame.CarCount; car++) frame.Cars[car] = _measured[car];
            if (Loses) frame.Cars[1].Spot = TrackSpot.NotInWorld;
        }

        private void Look(Frame frame, int car, double now)
        {
            var place = (Truth(car, now) + (((_random.NextSingle() * 2) - 1) * Noise)) / Stage.Race.Track.AboutLength;
            _measured[car] = frame.Cars[car];
            (_measured[car].LapFraction, _measured[car].SeenAt, _measured[car].Spot, _measured[car].OnPitRoad) = (Shows[car] ?? (float)(place - Math.Floor(place)), now, TrackSpot.OnTrack, false);
        }
    }

    /// <summary>From one place to the next one on a closed lap, forwards as well as back.</summary>
    private static double Way(double from, double to, double length) => Math.IEEERemainder(to - from, length);

    /// <param name="frames">Frames in a second.</param>
    /// <param name="between">Seconds between two measurements.</param>
    /// <param name="late">So much longer it can take.</param>
    /// <param name="noise">Metres by which a measurement is wrong.</param>
    /// <param name="shakes">Metres per second by which a dot may be faster or slower than its car for a moment.</param>
    [Theory]
    [InlineData(60, 0.2, 0, 0, 4)]
    [InlineData(60, 0.2, 0.06, 1.5, 30)]
    [InlineData(5, 0.2, 0, 0, 4)]
    [InlineData(5, 0.2, 0, 1.5, 15)]
    [InlineData(60, 0.016, 0, 0, 4)]
    [InlineData(100, 0.1, 0.02, 0.5, 22)]
    public void Between_two_measurements_a_car_drives_on_and_never_back(double frames, double between, double late, float noise, double shakes)
    {
        var cars = new Cars(frames) { Between = between, Late = late, Noise = noise };
        var before = Enumerable.Repeat(double.NaN, 4).ToArray();
        cars.Watch(60, () =>
        {
            for (var car = 0; car < 4; car++)
            {
                var way = Way(before[car], cars.Shown(car), cars.Length);
                before[car] = cars.Shown(car);
                if (cars.Now < 2) continue;
                Assert.True(way > 0, $"{cars.Now:F2} s: car {car} goes back by {-way:F2} m or stands");
                Assert.True(way <= (Fastest * Picture) + 0.01, $"{cars.Now:F2} s: car {car} jumps by {way:F2} m");
                // Never farther than it is, but for the error of the measurement, and not long behind.
                var behind = Way(cars.Shown(car), cars.Truth(car, cars.Now), cars.Length);
                Assert.InRange(behind, -noise - 0.01, (((between * 1.4) + late + 0.03) * cars.Speed(car, cars.Now - 0.1)) + (2 * noise));
                Assert.InRange((way / Picture) - cars.Speed(car, cars.Now - (between * 0.7)), -shakes, shakes);
            }
        });
    }

    /// <summary>The game was busy, or the line to it: a car goes to where it was seen last and waits there. Nobody guesses, and afterwards it does not jump.</summary>
    [Fact]
    public void When_the_news_comes_late_a_car_waits_where_it_was_seen_last()
    {
        var cars = new Cars();
        var (before, known, stood) = (double.NaN, 0.0, 0);
        cars.Watch(20, () =>
        {
            cars.Between = cars.Now is > 10 and < 10.3 ? 0.9 : 0.2;
            var way = Way(before, cars.Shown(1), cars.Length);
            before = cars.Shown(1);
            if (cars.Now is > 10.3 and < 11.0) known = Math.Max(known, cars.Shown(1));
            if (cars.Now < 2) return;
            Assert.InRange(way, 0, (Fastest * Picture) + 0.01);
            if (way == 0) stood++;
            if (cars.Now > 12.5) Assert.InRange(Way(cars.Shown(1), cars.Truth(1, cars.Now), cars.Length), 0, 25);
        });
        // 0.9 seconds without news, and a quarter of a second to get there.
        Assert.InRange(stood, 15, 22);
        Assert.InRange(known, 1, cars.Length);
    }

    /// <summary>Towed to his box, or put back on the track: that is no drive. No picture may show the car on its way.</summary>
    [Fact]
    public void A_car_that_somebody_has_moved_is_there_at_once()
    {
        var cars = new Cars();
        var (before, jumps) = (double.NaN, 0);
        cars.Watch(20, () =>
        {
            if (cars.Now > 10) cars.Moved[2] = -1500;
            var way = Way(before, cars.Shown(2), cars.Length);
            before = cars.Shown(2);
            if (cars.Now < 2) return;
            if (way is >= 0 and <= (Fastest * Picture) + 0.01) return;
            jumps++;
            Assert.InRange(cars.Now, 10, 10.3);
            Assert.InRange(way, -1520, -1440);
        });
        Assert.Equal(1, jumps);
    }

    /// <summary>LMU holds some cars at the very end of the lap while they drive through the pit lane, and then shows them where they really are.</summary>
    [Fact]
    public void A_car_that_the_game_held_at_the_line_catches_up_without_a_jump()
    {
        var cars = new Cars();
        var (before, line, released) = (double.NaN, double.NaN, double.NaN);
        cars.Watch(cars.Length / 55 * 3, () =>
        {
            var place = cars.Truth(1, cars.Now) % cars.Length;
            // The first time that it comes to the line it stays there for three seconds.
            if (double.IsNaN(line) && cars.Now > 5 && place < 100) line = cars.Now;
            var held = cars.Now < line + 3;
            cars.Shows[1] = held ? 0.999995f : null;
            var way = Way(before, cars.Shown(1), cars.Length);
            before = cars.Shown(1);
            if (cars.Now < 2) return;
            Assert.True(way is >= -0.01 and <= (Fastest * Picture) + 0.01, $"{cars.Now:F2} s: {way:F2} m");
            if (held && cars.Now > line + 1) Assert.InRange(Way(cars.Shown(1), 0, cars.Length), -1, 60);
            if (!held && double.IsNaN(released) && Way(cars.Shown(1), cars.Truth(1, cars.Now), cars.Length) < 25 && cars.Now > line) released = cars.Now;
        });
        Assert.InRange(released - line, 3, 8);
    }

    /// <summary>In practice he is often alone. Then nobody else's measurement says when it is time.</summary>
    [Fact]
    public void Alone_on_the_track_he_glides_as_well()
    {
        var cars = new Cars(cars: 1);
        var before = double.NaN;
        cars.Watch(20, () =>
        {
            var way = Way(before, cars.Shown(0), cars.Length);
            before = cars.Shown(0);
            if (cars.Now > 2) Assert.InRange(way, 0.5, (Fastest * Picture) + 0.01);
        });
    }

    /// <summary>He is measured in every frame and the others five times a second: shown with what is known of him this very moment he would be ahead of a car that is beside him.</summary>
    [Fact]
    public void Two_cars_side_by_side_stay_side_by_side()
    {
        var cars = new Cars { OwnIsFresh = true };
        cars.Watch(30, () =>
        {
            if (cars.Now < 2) return;
            // Every car has its own speed: what counts is that he is as far behind the truth as another one, in seconds.
            var (mine, his) = (Behind(0), Behind(1));
            Assert.InRange(mine - his, -0.05, 0.05);
        });

        double Behind(int car) => Way(cars.Shown(car), cars.Truth(car, cars.Now), cars.Length) / cars.Speed(car, cars.Now - 0.1);
    }

    /// <summary>A replay that was wound back or a restart, an overlay that was hidden for a while, a car that comes out of the garage: there is no way in between.</summary>
    [Fact]
    public void After_a_break_everybody_is_where_he_is_now()
    {
        var cars = new Cars();
        cars.Watch(10, () => { });
        cars.Pause = true;
        cars.Watch(16, () => { });
        cars.Pause = false;
        cars.Watch(16.01, () => { });
        AssertThere(0.21);

        // The clock only shakes: nothing moves back.
        var before = cars.Shown(1);
        cars.Follow(cars.Now - 0.05);
        Assert.Equal(before, cars.Shown(1));
        cars.Follow(cars.Now - 8);
        AssertThere(0.21);

        cars.Loses = true;
        cars.Watch(18, () => { });
        Assert.True(double.IsNaN(cars.Shown(1)));
        Assert.False(double.IsNaN(cars.Shown(2)));
        cars.Loses = false;
        cars.Watch(cars.Now + 0.01, () => { });
        AssertThere(0.25);

        void AssertThere(double late) => Assert.InRange(Way(cars.Shown(1), cars.Truth(1, cars.Now), cars.Length), 0, late * 80);
    }

    // ---- the pictures ----

    private static readonly DemoScript Few = DemoScript.Busy with { Field = [(DemoScript.Gtp, 1), (DemoScript.Lmp2, 1), (DemoScript.Gt3, 1)], Player = 2, Formation = 0 };

    /// <summary>
    /// A minute of a race as he sees it, thirty pictures a second: every dot goes forwards along the road, no farther from one picture to the next than a car can drive, and it is on
    /// its way in nearly every picture, also in the games that measure the cars only five times a second.
    /// </summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate, "map", 384, 272, 60)]
    [InlineData(Sim.LeMansUltimate, "map", 800, 560, 60)]
    [InlineData(Sim.LeMansUltimate, "map", 384, 272, 5)]
    [InlineData(Sim.LeMansUltimate, "strip", 700, 100, 60)]
    [InlineData(Sim.LeMansUltimate, "strip", 700, 100, 5)]
    [InlineData(Sim.IRacing, "map", 384, 272, 60)]
    [InlineData(Sim.IRacing, "strip", 700, 100, 60)]
    public void In_every_picture_a_dot_is_a_little_farther_on_its_way(Sim game, string shape, int width, int height, double frames)
    {
        var stage = new ViewsStage(0, Few with { Sim = game }, frames);
        var overlay = new MapOverlay();
        // var style = stage.Style(overlay, settings: new OverlaySettings { Width = width, Height = height, Options = { ["shape"] = shape, ["stop"] = "off" } });  // 261231-193552 CLA
        var style = stage.Style(overlay, settings: new OverlaySettings { Width = width, Height = height, Options = { ["shape"] = shape, ["stop"] = "off", ["cars"] = "class" } });  // 261231-193552 CLA
        // Until everybody knows the road.
        stage.Run(200);
        Assert.True(shape == "strip" || stage.Race.Track.Outline.Count > 0);
        var before = new Dictionary<Rgba, (float X, float Y)>();
        var (stood, pictures) = (0, 0);
        for (var now = 200.0; now < 260; now += Picture)
        {
            stage.Run((Math.Floor((now + 0.0001) * frames) - 0.5) / frames);
            stage.Context.Late = Math.Max(0, now - stage.Race.Now);
            var list = stage.Draw(overlay, style);
            var road = shape == "strip" ? null : list.PointsOf(list.Commands.ToArray().First(command => command.Kind == DrawKind.Path)).ToArray();
            for (var car = 0; car < 2; car++)
            {
                if (stage.Frame.Cars[car].OnPitRoad) continue;
                var color = ClassPlates.For(stage.Race.Info.Driver(car)!, PlateStyle.RealPlates, car + 1).Plate;
                // The ring of the driver and the line through the strip can have the same colour, but not the same size.
                var dot = list.Commands[list.Still..].ToArray().Single(command => command.Color == color && command.Box.Width is > 3 and < 13);
                (float X, float Y) at = (dot.Box.X + (dot.Box.Width / 2f) + (dot.IsShifted ? dot.X0 : 0), dot.Box.Y + (dot.Box.Height / 2f) + (dot.IsShifted ? dot.Y0 : 0));
                if (before.TryGetValue(color, out var last)) Check(last, at, road);
                before[color] = at;
            }
        }
        // A quarter of a pixel is the least that is shown, and in many windows a slow car needs two pictures for it.
        Assert.InRange(pictures, 3000, 3700);
        Assert.InRange(stood, 0, pictures / 4);

        void Check((float X, float Y) last, (float X, float Y) at, float[]? road)
        {
            pictures++;
            var (x, y) = (at.X - last.X, at.Y - last.Y);
            var way = MathF.Sqrt((x * x) + (y * y));
            if (way == 0)
            {
                stood++;
                return;
            }
            // From one lap to the next the strip begins anew.
            if (road is null && x < -width / 2) return;
            var length = road is null ? width - 26 : Length(road);
            Assert.True(way < (Fastest * Picture / stage.Race.Track.AboutLength * length) + 0.5f, $"a jump of {way} pixels from {last} to {at}");
            if (road is null) Assert.True(x > 0, $"back from {last} to {at}");
            else Assert.True((x * Along(road, last).X) + (y * Along(road, last).Y) > -0.3f, $"back from {last} to {at}");
        }
    }

    private static float Length(float[] road)
    {
        var sum = 0f;
        for (var i = 2; i < road.Length; i += 2) sum += MathF.Sqrt(((road[i] - road[i - 2]) * (road[i] - road[i - 2])) + ((road[i + 1] - road[i - 1]) * (road[i + 1] - road[i - 1])));
        return sum;
    }

    /// <summary>Which way the road goes beside this place.</summary>
    private static (float X, float Y) Along(float[] road, (float X, float Y) at)
    {
        var (best, least) = (2, float.MaxValue);
        for (var i = 2; i < road.Length; i += 2)
        {
            var far = Surface.Distance(at.X, at.Y, road[i - 2], road[i - 1], road[i], road[i + 1]);
            if (far < least) (best, least) = (i, far);
        }
        Assert.True(least < 0.5f, $"{at} is {least} pixels beside the road");
        var (x, y) = (road[best] - road[best - 2], road[best + 1] - road[best - 1]);
        var length = MathF.Sqrt((x * x) + (y * y));
        return (x / length, y / length);
    }

    /// <summary>Nothing has moved by a pixel: then nothing is written that would have to be painted.</summary>
    [Theory]
    [InlineData("map")]
    [InlineData("strip")]
    public void While_everybody_stands_no_picture_is_painted(string shape)
    {
        var stage = new ViewsStage(300, ViewsStage.Script with { Sim = Sim.LeMansUltimate });
        var overlay = new MapOverlay();
        var style = stage.Style(overlay, settings: new OverlaySettings { Options = { ["shape"] = shape } });
        var places = stage.Frame.Cars.Take(stage.Frame.CarCount).Select(car => car.LapFraction).ToArray();
        stage.Edit = frame =>
        {
            for (var car = 0; car < frame.CarCount; car++) (frame.Cars[car].LapFraction, frame.Cars[car].Speed) = (places[car], 0);
        };
        stage.Run(303);
        var (before, dirty) = (stage.Draw(overlay, style), new DirtyRegion());
        for (var i = 0; i < 10; i++)
        {
            stage.Run(303 + (i * 0.25));
            var now = stage.Draw(overlay, style);
            dirty.Clear();
            dirty.Compare(before, now);
            Assert.True(dirty.IsEmpty);
            before = now;
        }
    }
}
