using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>What he has said before counts: of a car, of a place, of the rain. "Less than before" is only right where there was a before.</summary>
public sealed class DirectorMemoryTests
{
    private const int Lap = 5;
    private static readonly PictureRules Rules = new(new Units(true, true), true, false);

    /// <summary>He has one rival, and hears of this kind of thing.</summary>
    // private static DirectorRace RaceWith(string kind) =>  // 261231-193552 CLA
    internal static DirectorRace RaceWith(string kind) =>  // 261231-193552 CLA
        new(DirectorRace.Calm with { Field = [(DemoScript.Gtp, 2), (DemoScript.Gt3, 2)], Player = 2 }, settings => settings.Engineer.SilentKinds = [.. new[] { "coaching", "gaps", "short-races", "places" }.Where(one => one != kind)]);

    // private static int RivalOf(DirectorRace race) => race.Race.Standings.Mine!.Rows.ToArray().Select(row => row.Car).Single(car => car != race.Race.Me);  // 261231-193552 CLA
    internal static int RivalOf(DirectorRace race) => race.Race.Standings.Mine!.Rows.ToArray().Select(row => row.Car).Single(car => car != race.Race.Me);  // 261231-193552 CLA

    /// <summary>The car drives so much of a lap in front of him (below 0 behind him), also on the clock of the game.</summary>
    // internal static void Put(DirectorRace race, Frame frame, int car, float by)  // 261231-193552 CLA
    internal static void Put(DirectorRace race, Frame frame, int car, float by, int lapsAhead = 0)  // 261231-193552 CLA
    {
        var lap = race.Info.Driver(car)!.ReferenceLap;
        // DirectorReasonTests.Follow(frame, car, lapsAhead: 0, by: by);  // 261231-193552 CLA
        DirectorReasonTests.Follow(frame, car, lapsAhead, by);  // 261231-193552 CLA
        var at = frame.PlayerCar.SimTimeAtPosition + (by * lap);
        frame.Cars[car].SimTimeAtPosition = at < 0 ? at + lap : at >= lap ? at - lap : at;
    }

    /// <summary>In five of eleven recorded races he compared the gap to a car in front with one from the time when it was behind: "one point three ahead, less than before".</summary>
    [Fact]
    public void A_gap_is_never_compared_with_one_from_the_other_side()
    {
        var race = RaceWith("gaps");
        race.To(Lap, 0.02f);
        // var (rival, by) = (RivalOf(race), 0.03f);  // 261231-193552 CLA
        var (rival, by, began) = (RivalOf(race), 0.05f, race.Race.Frame.PlayerCar.RaceDistance);  // 261231-193552 CLA
        // Whoever comes closer, from the front or from behind, wins so much of a lap on every lap.
        // race.Game = frame => Put(race, frame, rival, by);  // 261231-193552 CLA
        race.Game = frame => Put(race, frame, rival, by * Math.Max(0.1f, 1 - ((float)(frame.PlayerCar.RaceDistance - began) * 0.14f)));  // 261231-193552 CLA
        Assert.True(race.Until(() => About("gap.ahead").Count > 0, 600), race.Story());
        // by = -0.02f;  // 261231-193552 CLA
        // removed  261231-193552 CLA
        (by, began) = (-0.05f, race.Race.Frame.PlayerCar.RaceDistance);
        Assert.True(race.Until(() => About("gap.behind").Count > 0, 900), race.Story());
        Assert.DoesNotContain(About("gap.behind")[0].Facts.Facts, fact => fact.Path is "behind.gap_since" or "behind.gap_before_s");
        // by = -0.04f;  // 261231-193552 CLA
        // removed  261231-193552 CLA
        // Assert.True(race.Until(() => About("gap.behind").Count > 1, 900), race.Story());  // 261231-193552 CLA
        // removed  261231-193552 CLA
        // Assert.Contains(About("gap.behind")[1].Facts.Facts, fact => fact.Path is "behind.gap_since" or "behind.gap_trend");  // 261231-193552 CLA
        Assert.Contains(About("gap.behind")[0].Facts.Facts, fact => fact.Path == "behind.gap_trend" && fact.Text == "closing");  // 261231-193552 CLA

        List<Call> About(string call) => [.. race.Line.Heard.Where(heard => heard.Call.Name == call && heard.Call.Car == rival).Select(heard => heard.Call)];
    }

    /// <summary>"Car behind is back out, a tenth", and two laps later "four seconds behind, less than before". It was less than another car had, four laps ago. For him it is "the car behind", whoever drives it.</summary>
    [Fact]
    public void The_car_behind_is_the_car_behind_whoever_it_is()
    {
        var gaps = new GapNotice();
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        gaps.Begin();
        Hears(car: 7, 4.8f);
        Assert.Equal(4.8f, Remembers(7));
        Hears(car: 8, 0.1f);
        Assert.Null(Remembers(7));
        Assert.Equal(0.1f, Remembers(8));
        // Six laps later nobody knows the number any more.
        race.Run(7 * Notice.LapTime(race.Race));
        Assert.Null(Remembers(8));

        void Hears(int car, float gap) => gaps.Heard(race.Race, new Call("rival.back", new FactSheet(default, sendNames: false), Car: car, Line: new Line("rival.back", 3, "", [new Fact("behind.gap_s", FactKind.Seconds, gap, "", default)], 1)));
        float? Remembers(int car) => gaps.HeardOf(race.Race, car, 1);
    }

    /// <summary>"Car behind is back out, five point two", and a minute later "Car behind, five point three": he knew that.</summary>
    [Fact]
    public void Whoever_has_told_a_gap_it_is_not_told_again_at_once()
    {
        var race = RaceWith("gaps");
        race.To(Lap, 0.02f);
        var rival = RivalOf(race);
        race.Game = frame => Put(race, frame, rival, -0.04f);
        race.Run(20);
        Assert.True(race.Director.Handle(Hearing.Understand("How far is the car behind?", Language.English), race.Race));
        Assert.True(race.Until(() => race.Said.LastOrDefault()?.StartsWith("answer.", StringComparison.Ordinal) == true, 60), race.Story());
        var (answered, before) = (race.Race.Now, race.Times("gap.behind"));
        race.Until(() => race.Times("gap.behind") > before, 3 * Notice.LapTime(race.Race));
        Assert.True(race.Times("gap.behind") == before, $"{answered:0} {race.Story()}");
    }

    /// <summary>In five recorded races "the car behind is out of the race" was said while another one was half a second to two seconds behind him.</summary>
    [Theory]
    [InlineData(true, "^Car .* is out of the race.$")]
    [InlineData(false, "^The car behind is out of the race.$")]
    public void Only_where_nobody_else_can_be_meant_the_car_behind_is_out(bool isAnotherThere, string words)
    {
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var mine = race.Race.Standings.Mine!.Rows.ToArray().Select(row => row.Car).Where(car => car != race.Race.Me).ToArray();
        var isOut = false;
        race.Game = frame =>
        {
            // The others of his class are far away, or one of them has taken the place.
            for (var i = 1; i < mine.Length; i++) Put(race, frame, mine[i], isAnotherThere && i == 1 ? -0.04f : -0.3f - (0.05f * i));
            if (isOut) (frame.Cars[mine[0]].Outcome, frame.Cars[mine[0]].Spot, frame.Cars[mine[0]].Speed) = (CarOutcome.Retired, TrackSpot.OffTrack, 0);
            else Put(race, frame, mine[0], -0.02f);
        };
        race.Run(30);
        isOut = true;
        Assert.True(race.Until(() => race.Times("rival.retired") > 0, 200), race.Story());
        Assert.Matches(words, race.Line.Heard.Last(heard => heard.Call.Name == "rival.retired").Text);
    }

    /// <summary>"P five after the start", and four minutes later "P ten now, down one place".</summary>
    [Fact]
    public void Places_are_counted_from_the_one_he_has_heard_last()
    {
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var place = race.Race.Standings.PlaceOf(race.Race.Me);
        Assert.Equal(4, Lost(told: place - 4));
        // Nobody has told him yet: then what the game says.
        Assert.Equal(1, Lost(told: null));
        // He believes that he is further back: he would not understand that he has lost one.
        Assert.Equal(0, Lost(told: place + 2));
        Assert.DoesNotMatch("(?i)place|down", Words(told: place + 2));

        FactSheet Sheet(float? told) => RacePicture.For("place.lost", race.Race, Rules, new CallSubject(-1, Event: new RaceEvent { Kind = RaceEventKind.PositionLost, Car = race.Race.Me, Before = place - 1, Value = place }, Told: told));
        float Lost(float? told) => Sheet(told).Facts.FirstOrDefault(fact => fact.Path == "event.lost").Value;
        string Words(float? told) => new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English)).Say("place.lost", Sheet(told))!.Text;
    }

    /// <summary>He has passed somebody in a fight and seen it himself. The number he has not seen, and in a recorded race he heard nothing of nine places in ten minutes.</summary>
    [Fact]
    public void After_a_silent_lap_he_hears_where_he_is_now()
    {
        var race = RaceWith("places");
        race.To(Lap, 0.02f);
        var (rival, by) = (RivalOf(race), 0.004f);
        race.Game = frame => Put(race, frame, rival, by);
        race.Run(20);
        // He asks, so he knows it.
        Assert.True(race.Director.Handle(Hearing.Understand("What place am I in?", Language.English), race.Race));
        race.Run(10);
        var before = race.Race.Standings.PlaceOf(race.Race.Me);
        by = -0.004f;
        Assert.True(race.Until(() => race.Times("place.gained") > 0, 3 * Notice.LapTime(race.Race)), race.Story());
        var (from, _, _, call) = race.Line.Heard.Last(heard => heard.Call.Name == "place.gained");
        Assert.Equal(before - 1, call.Facts.Facts.First(fact => fact.Path == "me.place").Value);
        Assert.True(from - race.Line.Heard[^2].Until >= Notice.LapTime(race.Race), race.Story());
        // Once is enough.
        race.Run(400);
        Assert.Equal(1, race.Times("place.gained"));
    }

    /// <summary>It drips again for a minute, and he said a second time that it has stopped.</summary>
    [Fact]
    public void That_the_rain_has_stopped_is_told_once()
    {
        var race = new DirectorRace(DirectorRace.Calm with { Weather = [new(0, 3, 0.4f)] });
        var rain = 0.4f;
        race.Game = frame => (frame.Weather.Rain, frame.Weather.Wetness) = (rain, 4);
        race.To(Lap, 0.02f);
        rain = 0;
        Assert.True(race.Until(() => race.Times("rain.stop") == 1, 300), race.Story());
        race.Run(150);
        rain = 0.3f;
        race.Run(70);
        rain = 0;
        race.Run(500);
        Assert.Equal(1, race.Times("rain.stop"));
    }

    /// <summary>Two laps to go are three minutes, and at Le Mans nearly eight: he was silent for seven of them.</summary>
    [Theory]
    [InlineData(1.5f, 150, true)]
    [InlineData(1.5f, 340, false)]
    [InlineData(0.9f, 200, true)]
    [InlineData(1.5f, float.NaN, true)]
    [InlineData(2.5f, 200, false)]
    public void The_end_of_a_race_is_measured_in_minutes_where_a_lap_is_long(float laps, float seconds, bool ends)
    {
        var race = new DirectorRace();
        race.To(2, 0.02f);
        Planted.Set(race.Race.Finish, nameof(RaceFinish.LapsToGo), laps);
        Planted.Set(race.Race.Finish, nameof(RaceFinish.SecondsToGo), seconds);
        Assert.Equal(ends, Talk.Moment.Ends(race.Race));
    }
}
