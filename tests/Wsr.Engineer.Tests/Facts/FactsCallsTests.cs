using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>Whole races, and at every moment the calls that can come up then: each must find its facts and become a true sentence in every language.</summary>
[Collection(FactsCollection.Name)]
public sealed class FactsCallsTests
{
    private static readonly Language[] Languages = Enum.GetValues<Language>();
    private static readonly Dictionary<Language, Phrases> Voices = Languages.ToDictionary(language => language, language => new Phrases(language, Character.CalmPro, new SpeakingTime(language)));

    /// <summary>What happened in a race: every call that was said, and everything that went wrong.</summary>
    private sealed class Story
    {
        /// <summary>By call and by the case of it that was true.</summary>
        public SortedDictionary<string, List<string>> Said { get; } = new(StringComparer.Ordinal);
        public List<string> Wrong { get; } = [];
        public SortedSet<string> Silent { get; } = new(StringComparer.Ordinal);
    }

    private static Story Play(FactsRace play, double until, double step = 0.25)
    {
        var story = new Story();
        var next = 0.0;
        play.To(until, step, news => { foreach (var (call, subject) in Due(play.Race, news)) Speak(play, story, call, subject); }, () =>
        {
            if (play.Race.Now < next) return;
            next = play.Race.Now + 5;
            foreach (var (call, subject) in Now(play.Race)) Speak(play, story, call, subject);
            foreach (var call in Phrases.Calls.Where(call => call.StartsWith("answer.", StringComparison.Ordinal))) Speak(play, story, call, new CallSubject(-1));
        });
        return story;
    }

    /// <summary>The calls that an event brings about, as the director asks for them.</summary>
    private static IEnumerable<(string Call, CallSubject Subject)> Due(RaceState race, RaceEvent news)
    {
        var (me, car) = (race.Me, news.Car);
        var isRival = car >= 0 && car != me && race.SameClass(car, me);
        var subject = new CallSubject(car == me ? -1 : car, Event: news);
        return (news.Kind, car == me, isRival) switch
        {
            (RaceEventKind.GreenFlag or RaceEventKind.CautionEnded, _, _) => [("flag.green", subject)],
            (RaceEventKind.LastLap, _, _) => [("flag.last-lap", subject)],
            (RaceEventKind.PlayerFinished, _, _) => [("flag.finish", subject)],
            (RaceEventKind.PositionGained, true, _) => [("place.gained", subject)],
            (RaceEventKind.PositionLost, true, _) => [("place.lost", subject), ("answer.what-was-that", subject)],
            (RaceEventKind.LapCompleted, true, _) when race.Laps[me].Last > 0 => [("lap.time", subject)],
            (RaceEventKind.PersonalBest, true, _) => [("lap.best", subject)],
            (RaceEventKind.ClassBest, true, _) => [("lap.class-best", subject)],
            (RaceEventKind.PaceSlower, true, _) => [("pace.down", subject)],
            (RaceEventKind.PaceFaster, true, _) => [("pace.up", subject)],
            (RaceEventKind.PenaltyGiven, true, _) => [("penalty.given", subject), ("answer.what-was-that", subject)],
            (RaceEventKind.PenaltyServed, true, _) => [("penalty.served", subject)],
            (RaceEventKind.IncidentPoints, true, _) => [("limits.count", subject), ("answer.what-was-that", subject)],
            (RaceEventKind.PitExited, true, _) when news.Before >= 2 => [("stop.out", subject), ("answer.what-did-i-miss", subject)],
            (RaceEventKind.BlueFlag, true, _) => [("flag.blue", subject), ("answer.what-was-that", subject)],
            (RaceEventKind.WetnessChanged, _, _) when race.Weather.Track == TrackTrend.Drying => [("track.drying", subject)],
            (RaceEventKind.WetnessChanged, _, _) when race.Weather.Track == TrackTrend.GettingWetter => [("track.wetter", subject)],
            (RaceEventKind.RainStarted, _, _) => [("rain.start", subject)],
            (RaceEventKind.RainStopped, _, _) => [("rain.stop", subject)],
            (RaceEventKind.DeclaredWet or RaceEventKind.DeclaredDry, _, _) when (race.Frame.Known & KnownFacts.WetDeclared) != 0 => [("weather.declared", subject)],
            (RaceEventKind.TyresAging, true, _) => [("tyres.aging", subject)],
            (RaceEventKind.TankLow, true, _) => [(race.Energy.Limiting ? "energy.low" : "fuel.low", subject)],
            (RaceEventKind.Retired, _, true) => [("rival.retired", subject)],
            (RaceEventKind.PitEntered, _, true) when race.Pits[car].InLane && IsNeighbour(race, car) => [("rival.pits", subject)],
            (RaceEventKind.PitExited, _, true) when news.Before >= 2 && !race.Pits[me].InLane && IsNeighbour(race, car) && race.Standings.Mine!.Rows[0].Car != car => [("rival.back", subject)],
            _ => [],
        };
    }

    /// <summary>The calls that a state brings about.</summary>
    private static IEnumerable<(string Call, CallSubject Subject)> Now(RaceState race)
    {
        if (race.Me < 0) yield break;
        var none = new CallSubject(-1);
        var (flags, own) = (race.Frame.Flags, race.Frame.PlayerCar.Flags);
        foreach (var (flag, name) in (IEnumerable<(TrackFlags, string)>)[(TrackFlags.Caution, "caution"), (TrackFlags.OneToGreen, "green-next"), (TrackFlags.Red, "red"), (TrackFlags.Yellow, "yellow"), (TrackFlags.Blue, "blue")])
            if ((flags & flag) != 0) yield return ("flag." + name, none);
        foreach (var (flag, name) in (IEnumerable<(CarFlags, string)>)[(CarFlags.Black, "black"), (CarFlags.Repair, "repair"), (CarFlags.Disqualified, "disqualified")])
            if ((own & flag) != 0) yield return ("flag." + name, none);
        if (race.Frame.Player.StallStatus is > PitStallStatus.Complete and var stall) yield return ("stall." + stall switch
        {
            PitStallStatus.TooFarLeft => "left", PitStallStatus.TooFarRight => "right", PitStallStatus.TooFarForward => "forward", PitStallStatus.TooFarBack => "back", PitStallStatus.BadAngle => "angle", _ => "no-repair",
        }, none);
        if (race.Frame.Player.OptionalRepairSeconds > 0) yield return ("repair.do", none);
        if (race.Traffic.FasterBehind is [{ MeetsIn: >= 0 } faster, ..]) yield return (faster.GroupSize >= 3 ? "traffic.group" : "traffic.faster", new CallSubject(faster.Car));
        if (race.Traffic.SlowerAhead is [{ MeetsIn: >= 0 } slower, ..]) yield return ("traffic.slower", new CallSubject(slower.Car));
        foreach (var hazard in race.Traffic.Hazards.ToArray())
            if (hazard.Hazard is HazardKind.StoppedCar or HazardKind.SlowCar) yield return (hazard.Hazard == HazardKind.StoppedCar ? "hazard.stopped" : "hazard.slow", new CallSubject(hazard.Car));
        if (race.Traffic.ClosingFast) yield return ("closing.fast", new CallSubject(race.Traffic.ClosingCar));
        if (race.Field.Slippery.Length > 0) yield return ("grip.low", none);
        if (race.Field.Traps.Length > 0) yield return ("trap", none);
        if (race.Weather.Crossover is { Active: true, Trust: Trust.Measured } crossover && crossover.Better != TyreKind.Unknown && crossover.Better != race.Tyres.Kind(race.Me)) yield return ("tyres.switch", none);
        if (race.Weather.Crossover is { Active: true, Trust: Trust.Estimated } maybe && maybe.Better != TyreKind.Unknown && maybe.Better != race.Tyres.Kind(race.Me)) yield return ("tyres.maybe", none);
        if (race.Session is not { IsRace: true, Racing: true } || race.Finish.Finished || race.Pits[race.Me].InLane) yield break;
        var whole = RacePicture.Whole(race, FactsRace.Rules);
        if (whole.Text("ahead.gap_trend") is "closing" or "growing" && whole.Has("ahead.gap_s")) yield return ("gap.ahead", none);
        if (whole.Text("behind.gap_trend") is "closing" or "growing" && whole.Has("behind.gap_s")) yield return ("gap.behind", none);
        if (whole.Has("behind.gap_s")) yield return ("mistake", none);
        if (race.Fuel.Margin > 0) yield return ("fuel.good", none);
        if (race.Fuel.Margin < 0) yield return ("fuel.short", none);
        if (race.Energy.Margin > 0) yield return ("energy.good", none);
        if (race.Energy.Margin < 0) yield return ("energy.short", none);
        if (whole.Find("me.clean_laps") is { Value: >= 3 }) yield return ("praise.clean", none);
        if (whole.Has("corner.lost_s")) yield return ("coach", none);
        if (whole.Has("limits.gone_on_lap")) yield return ("points.budget", none);
        if (!float.IsNaN(race.Prices.Cheapest(race.Info.Driver(race.Me)!.ClassId, race.Standings.Classes[0].ClassId))) yield return ("traffic.cheapest", none);
        if (whole.Has("weather.air_c") && RacePicture.For("sun.low", race, FactsRace.Rules).Facts.Count > 0) yield return ("sun.low", none);
        if (RacePicture.For("wind.tail", race, FactsRace.Rules).Facts.Count > 0) yield return ("wind.tail", none);
    }

    private static bool IsNeighbour(RaceState race, int car)
    {
        var sheet = RacePicture.Whole(race, FactsRace.Rules);
        var number = race.Info.Driver(car)!.CarNumber;
        return sheet.Text("ahead.car") == number || sheet.Text("behind.car") == number || sheet.Text("leader.car") == number;
    }

    /// <summary>
    /// Every wording whose facts are there, for every language and character, through the same check as the words of an AI. Each
    /// case of a call some times in a race, at different moments.
    /// </summary>
    private static void Speak(FactsRace play, Story story, string call, CallSubject subject)
    {
        const int often = 5;
        const double apart = 120;
        var sheet = play.For(call, subject);
        var cases = Phrases.Find(call).Cases;
        var holds = cases.FindIndex(part => part.Conditions.All(condition => Phrases.Holds(condition, sheet)));
        if (holds < 0)
        {
            story.Silent.Add($"{call} at {play.Race.Now:0}");
            return;
        }
        var name = $"{call} {string.Join(' ', cases[holds].Conditions)}";
        if (!story.Said.TryGetValue(name, out var said)) story.Said[name] = said = [];
        if (said.Count >= often || (said.Count > 0 && play.Race.Now - double.Parse(said[^1].Split(' ')[0]) < apart)) return;
        var lines = Languages.Select(language => Voices[language].Say(call, sheet)?.Text).ToList();
        if (lines.Contains(null)) story.Wrong.Add($"{name}: not in every language, {string.Join(" / ", lines)} <- {sheet.ToJson()}");
        said.Add($"{play.Race.Now:0}  {string.Join("  /  ", lines)}");
        foreach (var language in Languages)
        {
            foreach (var wording in cases[holds].Wordings.Where(wording => Enum.GetValues<Character>().Any(character => Phrases.IsFor(wording, language, character))))
                foreach (var text in new[] { wording.Short, wording.Long }.Distinct().Where(text => SampleFacts.Paths(text).All(path => Phrases.Holds(path, sheet))))
                    if (new SentenceCheck(language, sheet, isOurs: true).Check(Voices[language].Agree(text, sheet), brief: text == wording.Short) is { Ok: false } wrong) story.Wrong.Add($"{name}: {text} {wrong.Complaint} <- {sheet.ToJson()}");
        }
    }

    private static void Show(string name, Story story)
    {
        if (Environment.GetEnvironmentVariable("WSR_OUT") is not { Length: > 0 } folder) return;
        var text = new StringBuilder();
        foreach (var (call, said) in story.Said) text.AppendLine($"## {call}").AppendLine(string.Join('\n', said));
        text.AppendLine().AppendLine("## silent").AppendLine(string.Join('\n', story.Silent.Take(200)));
        text.AppendLine().AppendLine("## wrong").AppendLine(string.Join('\n', story.Wrong.Take(200)));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name + ".txt"), text.ToString());
    }

    /// <summary>
    /// Somebody asks for any call at any moment, about any car or place, with names and without, in litres and in gallons: what
    /// comes out is true or nothing. Nobody may get "box now" out of it because he has asked for it.
    /// </summary>
    [Theory]
    [InlineData(Sim.IRacing, 3)]
    [InlineData(Sim.LeMansUltimate, 9)]
    [InlineData(Sim.RFactor2, 16)]
    public void Whatever_is_asked_for_is_true_or_stays_unsaid(Sim sim, int player)
    {
        var play = new FactsRace(DemoScript.RainBegins with
        {
            Sim = sim, Field = Small.Field, Player = player, RaceSeconds = 2700, FuelAtStart = 0.7f,
            Plants = [new(PlantKind.Penalty, 900, 1100, player), new(PlantKind.RepairFlag, 1500, 1520, player, Strength: 12), new(PlantKind.OffTrack, 200, 2600, -1, 0.4f, Strength: 0.05f)],
        });
        var (random, wrong, said) = (new Random(5), new List<string>(), new HashSet<string>());
        RaceEvent happened = default;
        foreach (var at in new double[] { 3, 58, 64, 180, 700, 1000, 1480, 1700, 2000, 2400, 2790, 3000 })
        {
            play.To(at, 0.5, news => happened = random.Next(4) == 0 ? news : happened);
            foreach (var call in Phrases.Calls)
            {
                var rules = FactsRace.Rules with { Names = random.Next(2) == 0, Units = new Units(random.Next(4) > 0, random.Next(4) > 0) };
                var subject = random.Next(3) == 0 ? new CallSubject(-1) : new CallSubject(random.Next(23), random.Next(2) == 0 ? default : play.Race.Track.PlaceAt(random.NextSingle()), random.Next(2) == 0 ? default : happened);
                var sheet = RacePicture.For(call, play.Race, rules, subject);
                var language = Languages[random.Next(Languages.Length)];
                if (Voices[language].Say(call, sheet) is not { } line) continue;
                said.Add(call);
                var held = Phrases.Find(call).Cases.First(part => part.Conditions.All(condition => Phrases.Holds(condition, sheet)));
                foreach (var wording in held.Wordings.Where(wording => Phrases.IsFor(wording, language, Character.CalmPro)))
                    if (SampleFacts.Paths(wording.Long).All(path => Phrases.Holds(path, sheet)) && new SentenceCheck(language, sheet, isOurs: true).Check(Voices[language].Agree(wording.Long, sheet)) is { Ok: false } no)
                        wrong.Add($"{call} at {at}: {wording.Long} {no.Complaint} <- {sheet.ToJson()}");
                if (!rules.Names && play.Info.Drivers.Any(driver => line.Text.Contains(driver!.Name.Split(' ')[^1], StringComparison.Ordinal))) wrong.Add($"{call} names somebody: {line.Text}");
            }
        }
        Show("asked-" + sim, new Story { Wrong = { string.Join('\n', wrong) } });
        Assert.Empty(wrong);
        Assert.True(said.Count > 45, $"only {said.Count} calls");
    }

    /// <summary>A new sentence may speak of any block that is written here. For another one somebody has to say where its facts come from.</summary>
    [Fact]
    public void Every_block_a_sentence_speaks_of_is_written_by_somebody()
    {
        string[] elsewhere = ["marked", "test", "feel", "trial", "click", "wheel", "manual", "stint", "race", "corners", "corner_1", "corner_2", "spot_1", "pace", "trouble"];
        Assert.Empty(from call in Phrases.Calls from block in Blocks.UnknownIn(call) where !elsewhere.Contains(block) select $"{call}: {block}");
    }

    private static readonly DemoScript Small = DemoScript.Dry with { Field = [(DemoScript.Gtp, 7), (DemoScript.Lmp2, 6), (DemoScript.Gt3, 10)], Player = 3 };

    /// <summary>He gets out while the engineer looks at the window, and a car leaves the session between two frames.</summary>
    [Fact]
    public void Without_a_driver_and_with_cars_that_are_gone_nothing_breaks()
    {
        var play = new FactsRace(DemoScript.Dry with { Field = [(DemoScript.Gtp, 4)], Player = 2, RaceSeconds = 1800 }).WithoutStrategist();
        foreach (var hasDriver in new[] { true, false })
        {
            if (!hasDriver) play.Twist = frame => frame.PlayerIndex = -1;
            play.To(play.Truth.Time + 600);
            FactsRace.Plant(play.Race.Strategy, "Plan", new StopOption { Stops = [new PlannedStop(12, 40, float.NaN, 'D')] });
            FactsRace.Plant(play.Race.Strategy, "Window", (3, 12));
            foreach (var call in Phrases.Calls)
                foreach (var car in new[] { -1, 3, 60, Frame.MaxCars, 5000 })
                {
                    using var json = System.Text.Json.JsonDocument.Parse(play.For(call, new CallSubject(car, Event: new RaceEvent { Car = car })).ToJson());
                    Assert.False(!hasDriver && json.RootElement.TryGetProperty("me", out _), $"{call} speaks of a driver who is not there");
                }
        }
    }

    /// <summary>A race in which everything happens that a game can show: flags, a yellow, a car that stands, a slippery stretch, a place that catches people, low sun, a crooked stop.</summary>
    [Fact]
    public void A_race_in_iRacing_full_of_trouble()
    {
        var play = new FactsRace(Small with
        {
            RaceSeconds = 2700, PassCost = [.. Enumerable.Repeat(0.2f, 20)],
            Incidents = [new(500, 1, IncidentCause.OffTrack), new(700, 4, IncidentCause.CarContact), new(800, 4, IncidentCause.CarContact), new(1000, 4, IncidentCause.LossOfControl)],
            Plants =
            [
                new(PlantKind.Penalty, 1300, 1400, 3), new(PlantKind.RepairFlag, 1700, 1750, 3, Strength: 8), new(PlantKind.OffTrack, 200, 2200, -1, 0.62f, Strength: 0.08f),
                new(PlantKind.SlowPlace, 1900, 2100, -1, 0.3f, 0.12f, 0.12f), new(PlantKind.LateLaunch, 0, 9999, 3, Strength: 8),
            ],
        });
        var (standing, held) = (float.NaN, 5);
        play.Twist = frame =>
        {
            var now = frame.SessionTime;
            frame.Flags |= (now % 200 < 10 ? TrackFlags.Yellow : 0) | (now % 300 is > 20 and < 30 ? TrackFlags.Blue : 0) | (now is > 1100 and < 1180 ? TrackFlags.Caution : 0) | (now is > 1160 and < 1180 ? TrackFlags.OneToGreen : 0) | (now is > 2300 and < 2310 ? TrackFlags.Red : 0);
            (frame.Weather.SunHeight, frame.Weather.SunFrom) = (0.1f, (float)(now % 700 / 700 * Math.Tau));
            (frame.Weather.WindSpeed, frame.Weather.WindFrom) = (now < 1500 ? 4 : 11, 2.5f);
            if (frame.Player.InPitStall) (frame.Player.StallStatus, frame.Player.OptionalRepairSeconds) = ((PitStallStatus)(3 + ((int)now % 6)), 12);
            // A car of another class stands on the track for a while.
            ref var car = ref frame.Cars[20];
            if (now is < 900 or > 1000) standing = float.NaN;
            else if (float.IsNaN(standing)) (standing, held) = (car.LapFraction, car.LapsCompleted);
            if (!float.IsNaN(standing)) (car.LapFraction, car.LapsCompleted, car.Speed) = (standing, held, 0);
        };
        var story = Play(play, 2900);
        Show("trouble-iracing", story);
        Assert.Empty(story.Wrong);
        Assert.Empty(story.Silent);
    }

    [Fact]
    public void A_dry_race_in_LMU()
    {
        var play = new FactsRace(Small with
        {
            Sim = Sim.LeMansUltimate, RaceSeconds = 2700, Player = 9,
            Plants = [new(PlantKind.Penalty, 900, 1000, 9, Place: (int)PenaltyReason.TrackLimits), new(PlantKind.LostTopSpeed, 1200, 9999, 9, Strength: 1.5f)],
        });
        var story = Play(play, 2900);
        Show("dry-lmu", story);
        Assert.Empty(story.Wrong);
        Assert.Empty(story.Silent);
    }

    [Fact]
    public void A_drying_track()
    {
        var script = DemoScript.Drying with { Field = Small.Field, Player = 3, Plants = [new(PlantKind.ChangesTyres, 1000, 9999, 5, Strength: 0), new(PlantKind.ChangesTyres, 1000, 9999, 8, Strength: 0), new(PlantKind.ChangesTyres, 1000, 9999, 14, Strength: 0)] };
        var story = Play(new FactsRace(script), 3600);
        Show("drying", story);
        Assert.Empty(story.Wrong);
        Assert.Empty(story.Silent);
    }

    [Fact]
    public void Rain_that_begins_in_rFactor_2()
    {
        var story = Play(new FactsRace(DemoScript.RainBegins with { Sim = Sim.RFactor2, Field = Small.Field, Player = 16 }) { Twist = frame => frame.Known |= KnownFacts.WetDeclared }, 3000);
        Show("rain-rf2", story);
        Assert.Empty(story.Wrong);
        Assert.Empty(story.Silent);
    }
}
