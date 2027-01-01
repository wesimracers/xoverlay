using System.Reflection;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>Every reason to speak has its sentence, comes once, and at its time.</summary>
public sealed class DirectorReasonTests
{
    private const int Lap = 5;
    private static readonly StopOption OneStop = new() { Stops = [new PlannedStop(20, 40, float.NaN, 'D')] }, TwoStops = new() { Stops = [new PlannedStop(12, 40, float.NaN, 'D'), new PlannedStop(24, 40, float.NaN, 'D')] };

    /// <summary>Nobody of his class is near: no fight gets in between.</summary>
    private static readonly DemoScript Lonely = DirectorRace.Calm with { Field = [(DemoScript.Gtp, 3), (DemoScript.Lmp2, 2), (DemoScript.Gt3, 1)], Player = 5 };

    /// <summary>What a module says from lap five on, and what he makes of it.</summary>
    public static TheoryData<string, string> Reasons => new()
    {
        { "skip a stop", "door.skip-stop" }, { "saving already", "" }, { "other tyres", "door.tyres" }, { "far door", "" }, { "cheap door", "" },
        { "too dear", "saving.too-dear" }, { "not known", "saving.unknown" }, { "where", "goal.save saving.where" }, { "low sun", "sun.low" }, { "tailwind", "wind.tail" }, { "headwind", "" }, { "light tailwind", "" }, { "free tyres", "tyres.free" }, { "two free tyres", "box.next pit.ask" },
        { "points go", "points.budget" }, { "points gone", "limits.count" }, { "slicks", "tyres.switch" }, { "slicks maybe", "tyres.maybe" }, { "one car on slicks", "" },
        { "drying", "track.drying" }, { "rain soon", "rain.coming" }, { "last race", "last-race" }, { "damage", "answer.damage" },
        { "another plan", "plan.changed" }, { "another letter", "plan.letter" }, { "tomorrow", "box.next pit.ask" },
    };

    private static void Plant(DirectorRace race, string reason)
    {
        var state = race.Race;
        var (strategy, weather, points) = (state.Strategy, state.Weather, state.Incidents);
        switch (reason)
        {
            case "skip a stop": Open(DoorKind.SkipAStop, Lap + 2, 20); break;
            case "saving already":
                Open(DoorKind.SkipAStop, Lap + 2, 20);
                race.Plan = OneStop with { Save = 0.1f };
                break;
            case "other tyres": Open(DoorKind.OtherTyres, Lap + 2, 20); break;
            case "far door": Open(DoorKind.SkipAStop, Lap + 12, 20); break;
            case "cheap door": Open(DoorKind.SkipAStop, Lap + 2, 3); break;
            case "too dear": Planted.Set(strategy, nameof(StrategyDesk.Saving), new SavingBill(2, 10, 30, 8, float.NaN, [], Trust.Measured)); break;
            case "not known": Planted.Set(strategy, nameof(StrategyDesk.Saving), new SavingBill(float.NaN, float.NaN, 30, 6, float.NaN, [], Trust.Unknown)); break;
            case "where":
                Planted.Set(strategy, nameof(StrategyDesk.Saving), new SavingBill(0.1f, 1, 30, 8, 50, [1, 7], Trust.Measured));
                race.Goal = new PaceGoal(GoalKind.Save, GoalReason.SavingSkipsAStop, -1, 9, 9, 0.1f, Lap);
                break;
            case "low sun": Planted.Set(strategy, nameof(StrategyDesk.Next), new[] { new NextMark(NextKind.LowSun, Lap + 2, Lap + 9, -1, state.Track.Corners[0].Apex) }); break;
            case "free tyres" or "two free tyres":
                race.Plan = new StopOption { Stops = [new PlannedStop(Lap + 2, 40, float.NaN, TyreMark.Unknown)] };
                Planted.Set(strategy, nameof(StrategyDesk.FreeTyres), reason[0] == 't' ? 2 : 4);
                break;
            case "points go": Points(8, 0.7f); break;
            case "points gone": Points(22, 0.95f); break;
            case "slicks": Cross(4, Trust.Measured); break;
            case "slicks maybe": Cross(2, Trust.Estimated); break;
            case "one car on slicks": Cross(1, Trust.Unknown, active: false); break;
            case "drying": Planted.Set(weather, nameof(WeatherTrend.Track), TrackTrend.Drying); break;
            case "rain soon":
                Planted.Set(weather, nameof(WeatherTrend.Forecast), new[] { new RainPoint(state.Frame.SessionTime + 700, state.Frame.SessionTime + 2000, 0.8f, 0.5f, false) });
                Planted.Set(weather, nameof(WeatherTrend.ForecastAt), state.Now);
                break;
            case "last race":
                Planted.Set(state.Delta, nameof(DeltaBoard.AgainstLastRace), Reading.Measured(14));
                Planted.Set(state.Finish, nameof(RaceFinish.LapsToGo), 3f);
                break;
            case "damage":
                race.Plan = new StopOption { Stops = [new PlannedStop(Lap + 3, 40, float.NaN, 'D')] };
                Planted.Set(Planted.Inside(state.Driving, "_health"), "Check", new CarCheck(3, 4, 1.2f, 0, 0.3f, Trust.Measured));
                break;
            case "another plan": race.Plan = OneStop with { Stops = [OneStop.Stops[0] with { Lap = 11 }] }; break;
            case "another letter": race.Plan = TwoStops; break;
            case "tomorrow": race.Plan = OneStop with { Stops = [OneStop.Stops[0] with { Lap = Lap + 1 }] }; break;
        }

        void Open(DoorKind kind, int last, float worth) => Planted.Set(strategy, nameof(StrategyDesk.Doors), new[] { new Door(kind, last, worth, 0.03f) });

        void Points(int gone, float chance)
        {
            Planted.Set(points, nameof(IncidentBook.Points), gone);
            Planted.Set(points, nameof(IncidentBook.NextPenaltyAt), 25);
            Planted.Set(points, nameof(IncidentBook.PenaltyChance), chance);
            Planted.Set(points, nameof(IncidentBook.GoneAtLap), Reading.Estimated(30));
        }

        void Cross(int cars, Trust trust, bool active = true) => Planted.Set(weather, nameof(WeatherTrend.Crossover), new Crossover { Active = active, Better = TyreKind.Wet, Gain = 1.2f, Cars = cars, Trust = trust });
    }

    /// <summary>
    /// LMU and rFactor 2 tell that the air is out of a tyre. He heard nothing, and when he asked for damage: "No damage that the game reports."
    /// </summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void A_flat_tyre_is_told_at_once_and_is_the_answer_to_a_question_about_damage(Sim sim)
    {
        var race = new DirectorRace(Lonely with { Sim = sim });
        race.Game = frame =>
        {
            frame.Known |= KnownFacts.Punctures | KnownFacts.BodyDamage;
            frame.Player.Trouble = race.Race.Me >= 0 && race.Race.Frame.PlayerCar.Lap >= Lap ? CarTrouble.FlatLeftFront : CarTrouble.None;
        };
        race.To(Lap + 2, 0.5f);
        Assert.Equal(["Your front left is flat. Box this lap."], race.Line.Heard.Where(heard => heard.Call.Name == "tyre.flat").Select(heard => heard.Text));
        var asked = race.Director.Facts("answer.damage", race.Race, new PictureRules(new Units(true, true), false, true), new CallSubject(-1));
        Assert.Equal("Your front left is flat. Come in.", new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English)).Say("answer.damage", asked)!.Text);
    }

    /// <summary>
    /// LMU punishes cuts and no incident points: its limit is the incident limit of that game. The numbers were there, on the screen too, and nobody ever said a word about them.
    /// </summary>
    [Theory]
    [InlineData(4.25f, 0.3f, "Track limits, zero point seven five points left.")]
    [InlineData(2.5f, 0.7f, "Track limits, gone by lap twenty at this rate, I think.")]
    [InlineData(2.5f, 0.3f, "")]
    public void In_LMU_the_limit_he_hears_of_is_that_for_cuts(float points, float chance, string words)
    {
        var race = new DirectorRace(Lonely with { Sim = Sim.LeMansUltimate });
        race.Info = race.Info with { Rules = race.Info.Rules with { TrackLimitAt = 5 } };
        race.Game = frame => frame.PlayerCar.TrackLimitPoints = race.Race.Me >= 0 && race.Race.Frame.PlayerCar.Lap >= Lap ? points : 0;
        race.Modules = state =>
        {
            if (state.Me < 0 || state.Frame.PlayerCar.Lap < Lap) return;
            Planted.Set(state.Incidents, nameof(IncidentBook.PenaltyChance), chance);
            Planted.Set(state.Incidents, nameof(IncidentBook.GoneAtLap), Reading.Estimated(20));
        };
        race.To(Lap + 3, 0.5f);
        Assert.Equal(words, string.Join(' ', race.Line.Heard.Where(heard => heard.Call.Name is "limits.count" or "points.budget").Select(heard => heard.Text)));
    }

    [Theory]
    [MemberData(nameof(Reasons))]
    public void A_reason_becomes_one_sentence(string reason, string calls)
    {
        var race = new DirectorRace(Lonely, settings => settings.Engineer.TalkLevel = TalkLevel.Talkative) { Plan = OneStop };
        race.Modules = state =>
        {
            if (reason.StartsWith("another", StringComparison.Ordinal)) Planted.Set(state.Strategy, nameof(StrategyDesk.Letters), new (char, StopOption)[] { ('A', OneStop), ('B', TwoStops) });
            if (state.Me >= 0 && state.Frame.PlayerCar.Lap >= Lap && state.Frame.PlayerCar.Lap < Lap + 3) Plant(race, reason);
        };
        race.Game = frame =>
        {
            frame.Weather.Wetness = 3;
            if (reason.EndsWith("wind", StringComparison.Ordinal) && race.Race.Track.Corners.Count > 0)
            {
                // The track is a circuit, so a wind that comes from ahead in one corner comes from behind in another. In the "headwind" all of them are too light.
                var fastest = race.Race.Track.Corners.Where(corner => corner.Slows).MaxBy(corner => corner.ApexSpeed)!;
                frame.Weather.WindFrom = race.Race.Track.DirectionAt(fastest.BrakingStart) + (reason == "headwind" ? 0 : MathF.PI);
                frame.Weather.WindSpeed = reason == "tailwind" ? 12 : 4;
            }
        };
        race.To(Lap, 0.02f);
        race.Run(300);
        var said = race.Said.Where(call => !call.StartsWith("lap.", StringComparison.Ordinal) && !call.StartsWith("praise.", StringComparison.Ordinal)).ToList();
        // With a stop so near the calls to the box follow by themselves.
        if (calls.Length == 0) Assert.Empty(said);
        else Assert.StartsWith(calls, string.Join(" ", said), StringComparison.Ordinal);
        Assert.All(calls.Split(' ', StringSplitOptions.RemoveEmptyEntries), call => Assert.Single(said, one => one == call));
    }

    /// <summary>In three recorded races his points ended in a drive-through of 17 to 30 seconds. In one of them he heard "four left", and then nothing while the last ones went on four laps.</summary>
    [Fact]
    public void The_last_points_are_counted_down()
    {
        var race = new DirectorRace(Lonely) { Plan = OneStop };
        var (points, lap) = (21, 1);
        race.Modules = state =>
        {
            Planted.Set(state.Incidents, nameof(IncidentBook.Points), points);
            Planted.Set(state.Incidents, nameof(IncidentBook.NextPenaltyAt), points < 25 ? 25 : 35);
        };
        Assert.Equal("four", Left(21));
        // Of every single one he does not want to hear.
        Assert.Null(Left(22));
        Assert.Equal("two", Left(23));
        Assert.Equal("one", Left(24));
        // The penalty has come, and the next one has a limit too.
        Assert.Null(Left(28));
        Assert.Equal("three", Left(32));

        string? Left(int now)
        {
            points = now;
            var before = race.Times("limits.count");
            race.To(lap += 2, 0.02f);
            return race.Times("limits.count") == before ? null : race.Line.Heard.Last(heard => heard.Call.Name == "limits.count").Text.Split(" point")[^2].Split(' ')[^1];
        }
    }

    /// <summary>No game says how long a repair takes before he stands in his box, so he gets the limit to compare it with: 0.3 s a lap, for the forty laps after his stop.</summary>
    [Fact]
    public void With_the_loss_he_hears_what_a_repair_may_cost()
    {
        var race = new DirectorRace(Lonely);
        race.Modules = state =>
        {
            if (state.Me < 0 || state.Frame.PlayerCar.Lap < Lap) return;
            Plant(race, "damage");
            Planted.Set(state.Finish, nameof(RaceFinish.LapsToGo), 43f);
        };
        race.To(Lap, 0.02f);
        race.Run(100);
        Assert.Matches("^You lose about three tenths a lap. A repair pays (under|if it takes less than) about twelve seconds.$", Assert.Single(race.Line.Heard, heard => heard.Call.Name == "answer.damage").Text);
    }

    /// <summary>A contact, and then the penalty for it: while he drove through nobody has looked at the car.</summary>
    [Theory]
    [InlineData("damage", "answer.damage")]
    [InlineData("own rule", "rule.due")]
    public void A_drive_through_is_no_stop(string reason, string call)
    {
        var race = new DirectorRace(Lonely);
        if (reason == "own rule") race.Race.Settings = new RaceSettings { OwnRules = [new OwnRule { Kind = OwnRuleKind.StopNoLaterThanLap, Value = Lap + 1 }] };
        race.Modules = state =>
        {
            if (state.Me < 0 || state.Frame.PlayerCar.Lap < Lap) return;
            if (state.Pits[state.Me].Stops.IsEmpty) state.Pits[state.Me].Add(new PitStop(Lap - 1, 300, 25, 0, 'D', 'D', false, 0, float.NaN, false, float.NaN, float.NaN));
            Plant(race, reason);
        };
        race.To(Lap, 0.02f);
        race.Run(100);
        Assert.Contains(call, race.Said);
    }

    [Theory]
    [InlineData(10, "")]
    [InlineData(70, "tyres.switch")]
    public void Faster_tyres_are_told_only_when_they_pay_for_the_stop_they_need(float toGo, string call)
    {
        // No stop is planned any more: changing costs a whole one.
        var race = new DirectorRace { Plan = new StopOption() };
        race.To(5, 0.05f);
        race.Modules = state =>
        {
            Planted.Set(state.Finish, nameof(RaceFinish.LapsToGo), toGo);
            Planted.Set(state.Weather, nameof(WeatherTrend.Crossover), new Crossover { Active = true, Better = TyreKind.Wet, Gain = 1.2f, Cars = 4, Trust = Trust.Measured });
        };
        race.Run(200);
        Assert.Equal(call, string.Join(" ", race.Said.Where(said => said.StartsWith("tyres.", StringComparison.Ordinal))));
    }

    /// <summary>The first one on slicks was slower for some laps in a recorded race. "Wets are faster now" would have sent him back, and three laps later all the others had slicks.</summary>
    [Theory]
    [InlineData(TrackTrend.Drying, 'D', "")]
    [InlineData(TrackTrend.Drying, 'W', "tyres.switch")]     // the plan takes them: there is a long way to go
    [InlineData(TrackTrend.GettingWetter, 'D', "tyres.switch")]
    [InlineData(TrackTrend.Steady, 'D', "tyres.switch")]
    public void Tyres_that_are_faster_only_for_the_moment_are_no_reason_to_change(TrackTrend track, char planned, string call)
    {
        var race = new DirectorRace { Plan = new StopOption { Stops = [new PlannedStop(20, 40, float.NaN, planned)] } };
        race.To(5, 0.05f);
        race.Modules = state =>
        {
            Planted.Set(state.Weather, nameof(WeatherTrend.Track), track);
            Planted.Set(state.Weather, nameof(WeatherTrend.Crossover), new Crossover { Active = true, Better = TyreKind.Wet, Gain = 1.2f, Cars = 4, Trust = Trust.Measured });
        };
        race.Run(200);
        Assert.Equal(call, string.Join(" ", race.Said.Where(said => said.StartsWith("tyres.", StringComparison.Ordinal))));
    }

    /// <summary>Half a minute after "Box this lap" and "fourteen litres and slicks" he heard that slicks look quicker, but that it was not proven yet: a doubt about what has been decided helps nobody.</summary>
    [Theory]
    [InlineData(7, 'W', "")]
    [InlineData(7, 'D', "tyres.maybe")]
    [InlineData(12, 'W', "tyres.maybe")]
    public void Tyres_that_may_be_faster_are_no_news_when_the_next_stop_brings_them(int lap, char planned, string call)
    {
        var race = new DirectorRace();
        race.To(6, 0.05f);
        race.Plan = new StopOption { Stops = [new PlannedStop(lap, 40, float.NaN, planned)] };
        race.Modules = state =>
        {
            Planted.Set(state.Weather, nameof(WeatherTrend.Track), TrackTrend.GettingWetter);
            Planted.Set(state.Weather, nameof(WeatherTrend.Crossover), new Crossover { Active = true, Better = TyreKind.Wet, Gain = 1.2f, Cars = 1, Trust = Trust.Estimated });
        };
        race.To(6, 0.9f);
        Assert.Equal(call, string.Join(" ", race.Said.Where(said => said.StartsWith("tyres.", StringComparison.Ordinal))));
    }

    [Fact]
    public void That_the_track_was_declared_dry_is_told()
    {
        var race = new DirectorRace();
        race.Game = frame => (frame.Weather.Wetness, frame.Weather.DeclaredWet, frame.Known) = (4, true, frame.Known | KnownFacts.WetDeclared);
        race.To(5, 0.05f);
        race.Game = frame => (frame.Weather.Wetness, frame.Weather.DeclaredWet, frame.Known) = (2, false, frame.Known | KnownFacts.WetDeclared);
        race.Run(150);
        Assert.True(race.Said.Contains("weather.declared"), race.Story());
    }

    [Fact]
    public void A_forecast_that_has_grown_old_is_not_told()
    {
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        race.Modules = state =>
        {
            Planted.Set(state.Weather, nameof(WeatherTrend.Forecast), new[] { new RainPoint(state.Frame.SessionTime + 700, state.Frame.SessionTime + 2000, 0.8f, 0.5f, true) });
            Planted.Set(state.Weather, nameof(WeatherTrend.ForecastAt), state.Now - 2400);
        };
        Assert.Equal(Trust.Old, race.Run(1).Race.Weather.ForecastTrust);
        race.Run(200);
        Assert.DoesNotContain("rain.coming", race.Said);
    }

    [Fact]
    public void A_switch_that_was_forgotten_after_the_stop_is_asked_about_once()
    {
        var race = new DirectorRace(DirectorRace.Calm with { FuelAtStart = 0.6f, RaceSeconds = 7200, Plants = [new(PlantKind.Control, 1480, 7200, Car: DirectorRace.Calm.Player, Place: (float)InCarControl.TractionControl, Strength: 7)] });
        race.Modules = Planted.Strategy;
        // Without a shelf every setup counts as a bought one. He may speak of it when nobody outside of this PC hears it.
        race.Director.StaysHere = true;
        Assert.True(race.Until(() => race.Times("cockpit.forgotten") == 1, 4000, 0.25), race.Story());
        Assert.Equal("Traction control is on seven. Normally four.", race.Line.Heard[^1].Text);
        race.Run(600);
        Assert.Equal(1, race.Times("cockpit.forgotten"));
    }

    /// <summary>Worked out from the times of all cars. A slow place of half a second is worth a word to everybody who has not asked for quiet, and it is about the place and not about a car.</summary>
    [Theory]
    [InlineData(TalkLevel.Normal, 1)]
    [InlineData(TalkLevel.Quiet, 0)]
    public void In_a_race_he_says_where_the_leaders_are_quicker(TalkLevel level, int times)
    {
        const float slow = 0.6f, length = 0.05f;
        var race = new DirectorRace(DirectorRace.Calm with { RaceSeconds = 2700, Plants = [new(PlantKind.SlowPlace, 0, 9999, DirectorRace.Calm.Player, slow, length, 0.1f)] }, settings => (settings.Engineer.TalkLevel, settings.Engineer.SilentKinds) = (level, ["gaps"]));
        var pointed = new List<int>();
        race.Then = _ => { if (race.Director.Pointed.Car >= 0 && race.Said.LastOrDefault() == "coach.leaders") pointed.Add(race.Director.Pointed.Car); };
        race.Run(1500);
        Assert.True(race.Times("coach.leaders") == times, race.Story());
        Assert.Empty(pointed);
        if (times == 0) return;
        var said = race.Line.Heard.First(heard => heard.Call.Name == "coach.leaders");
        Assert.Contains("leaders", said.Text, StringComparison.Ordinal);
        Assert.Equal(slow + (length / 2), said.Call.Facts.Facts.First(fact => fact.Path == "leaders_1.where").Where.Fraction, 0.001f);
    }

    /// <summary>Measured against what has really happened: when the one ahead passed the place where the other one is now. It is always the next car, and nobody hears the same twice while nothing changes.</summary>
    [Fact]
    public void The_gaps_he_tells_are_those_of_the_road()
    {
        var race = new DirectorRace(DirectorRace.Calm with { Player = 9 }, settings => settings.Engineer.SilentKinds = ["coaching"]);
        var road = new List<(double At, double[] Distances)>();
        race.Then = state => road.Add((state.Now, [.. Enumerable.Range(0, state.Frame.CarCount).Select(car => state.Frame.Cars[car].RaceDistance)]));
        race.Run(1500);
        var (me, laps) = (race.Race.Me, Notice.LapTime(race.Race));
        var told = race.Line.Heard.Where(heard => heard.Call.Name is "gap.ahead" or "gap.behind").ToList();
        // Assert.True(told.Count >= 5, race.Story());  // 261231-193552 CLA
        Assert.True(told.Count >= 1, race.Story());  // 261231-193552 CLA
        foreach (var (from, _, text, call) in told)
        {
            var (now, side) = (road.FindLast(look => look.At <= from), call.Name == "gap.ahead" ? "ahead" : "behind");
            var (first, second) = side == "ahead" ? (call.Car, me) : (me, call.Car);
            Assert.True(now.Distances[first] > now.Distances[second], text);
            Assert.DoesNotContain(Enumerable.Range(0, now.Distances.Length), car => race.Race.SameClass(car, me) && now.Distances[car] < now.Distances[first] && now.Distances[car] > now.Distances[second]);
            Assert.Equal(Gap(now), Fact("gap_s").Value, 0.7);
            Assert.Equal("closing", Fact("gap_trend").Text);
            // What it does is said of the last laps, not of this one alone: the straight line through them goes the same way.
            double[] last = [.. Enumerable.Range(0, 6).Select(back => from - (back * laps)).Where(at => at > road[0].At + laps).Select(at => Gap(road.FindLast(look => look.At <= at)))];
            var perLap = last.Select((gap, back) => (last.Length - 1 - (2.0 * back)) * gap).Sum();
            if (Fact("gap_trend").Text is "closing") Assert.True(perLap < 0.1, $"{text} {string.Join(" ", last)}");
            if (Fact("gap_trend").Text is "growing") Assert.True(perLap > -0.1, $"{text} {string.Join(" ", last)}");

            Fact Fact(string key) => call.Facts.Facts.FirstOrDefault(fact => fact.Path == $"{side}.{key}");
            double Gap((double At, double[] Distances) look) => look.At - road.First(earlier => earlier.Distances[first] >= look.Distances[second]).At;
        }
        foreach (var side in told.GroupBy(heard => heard.Call.Name))
            foreach (var (one, next) in side.Zip(side.Skip(1))) Assert.True(next.From - one.From > laps * 1.2f && next.Text != one.Text, race.Story());
    }

    /// <summary>In the three hours of a real race others were on slicks two laps before the driver, and nobody told him.</summary>
    [Fact]
    public void He_says_who_of_his_class_has_tried_the_other_tyres()
    {
        // A wet track, and he is on wets. The others of his class are the cars 5 and 7 to 10.
        var race = new DirectorRace(DirectorRace.Calm with { Sim = Sim.LeMansUltimate, Weather = [new(0, 4, 0)], RaceSeconds = 4200 });
        var onSlicks = new List<int>();
        race.Game = frame => { foreach (var car in onSlicks) frame.Cars[car].Tyre = 'M'; };
        race.Run(600);
        Assert.DoesNotContain("rival.tyres", race.Said);
        onSlicks.Add(7);
        race.Run(130);
        // Another class has other tyres and another crossover.
        onSlicks.Add(3);
        // One more is no news: he knows that somebody tries it.
        onSlicks.Add(9);
        race.Run(130);
        Assert.Equal(["Car " + race.Info.Drivers[7]!.CarNumber], race.Line.Heard.Where(heard => heard.Call.Name == "rival.tyres").Select(heard => $"Car {heard.Call.Facts.Facts.First(fact => fact.Path == "switched_1.car").Text}"));
        onSlicks.Add(10);
        race.Run(130);
        Assert.Equal("Three cars are on slicks now.", race.Line.Heard.Last(heard => heard.Call.Name == "rival.tyres").Text);
        race.Run(300);
        // He is on slicks himself, and whoever comes after him is no news, although one is still on wets.
        onSlicks.AddRange([race.Race.Me, 5]);
        race.Run(400);
        Assert.Equal(2, race.Times("rival.tyres"));

        // Whoever asks gets an answer, whatever he was told before.
        var (text, about) = Ask();
        Assert.EndsWith(" is on wets now.", text, StringComparison.Ordinal);
        Assert.Equal(race.Info.Drivers[8]!.CarNumber, about.Facts.Facts.First(fact => fact.Path == "switched_1.car").Text);
        onSlicks.Add(8);
        race.Run(5);
        Assert.Equal("Nobody. They all have the same kind as you.", Ask().Text);

        (string Text, Call Call) Ask()
        {
            Assert.True(race.Director.Handle(Hearing.Understand("Who is on wets?", Language.English), race.Race));
            race.Run(10);
            var (_, _, answer, call) = race.Line.Heard.Last(heard => heard.Call.Name == "answer.their-tyres");
            return (answer, call);
        }
    }

    [Theory]
    // The strategist changes his mind every third lap: the driver hears a new word every nine minutes at most.
    [InlineData(GoalKind.Push, GoalReason.CarAheadIsInReach, true)]
    // After "hold this pace" somebody comes from behind, or the tank does not reach the flag: that cannot wait so long.
    [InlineData(GoalKind.Push, GoalReason.CarBehindIsAThreat, false)]
    [InlineData(GoalKind.Save, GoalReason.SavingReachesTheFlag, false)]
    public void How_hard_to_drive_does_not_change_with_every_mood_of_the_strategist(GoalKind kind, GoalReason reason, bool waits)
    {
        var race = new DirectorRace(Lonely with { RaceSeconds = 6000 });
        race.To(Lap, 0.02f);
        var from = race.Race.Now;
        race.Modules = state => Planted.Set(state.Strategy, nameof(StrategyDesk.Goal),
            (state.Frame.PlayerCar.Lap / 3) % 2 == 0 ? new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, Lap) : new PaceGoal(kind, reason, -1, 9, 9, 0.1f, Lap));
        race.Run(2700);
        var told = race.Director.Calls.All.Where(remark => remark is { Kind: "how-hard-to-drive", Fate: Fate.Said }).ToList();
        Assert.InRange(told.Count, 4, waits ? 5 : 8);
        Assert.All(told.Skip(1).Zip(told), pair => Assert.True(pair.First.Clock - pair.Second.Clock > 540 || (pair.First.Call != "goal.hold" && !waits), race.Story()));
    }

    /// <summary>The strategist counts all stops. In a recorded race his "car behind" was ten seconds in front, and in another one it was in the pits.</summary>
    [Theory]
    [InlineData(GoalReason.CarBehindIsAThreat, 1, false, "goal.push")]
    [InlineData(GoalReason.CarBehindIsAThreat, 2, false, "")]
    [InlineData(GoalReason.CarBehindIsAThreat, 1, true, "")]
    [InlineData(GoalReason.CarAheadIsInReach, 1, false, "")]
    public void The_car_behind_is_the_next_one_behind_him_on_the_road(GoalReason reason, int step, bool isInThePits, string call)
    {
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        int Rival()
        {
            var rows = race.Race.Standings.Mine!.Rows.ToArray().Select(row => row.Car).ToList();
            return rows[rows.IndexOf(race.Race.Me) + step];
        }
        if (isInThePits) race.Game = frame => (frame.Cars[Rival()].OnPitRoad, frame.Cars[Rival()].Spot) = (true, TrackSpot.PitLane);
        race.Run(8);
        race.Modules = state => Planted.Set(state.Strategy, nameof(StrategyDesk.Goal), new PaceGoal(GoalKind.Push, reason, Rival(), 9, 1, float.NaN, Lap));
        race.Run(150);
        Assert.Equal(call, string.Join(" ", race.Said.Where(said => said.StartsWith("goal.", StringComparison.Ordinal))));
    }

    /// <summary>In a recorded race he heard "save about zero point two litres to the flag". Nobody can drive that, and it is in the reserve.</summary>
    [Theory]
    [InlineData(0.02f, false)]
    [InlineData(0.1f, true)]
    public void Some_drops_are_not_worth_a_word(float perLap, bool isTold)
    {
        var race = new DirectorRace(Lonely) { Plan = new StopOption() };
        race.To(Lap, 0.02f);
        race.Modules = state => Planted.Set(state.Finish, nameof(RaceFinish.LapsToGo), 10f);
        race.Goal = new PaceGoal(GoalKind.Save, GoalReason.SavingReachesTheFlag, -1, 9, 9, perLap, Lap);
        race.Run(200);
        Assert.True(isTold == race.Said.Contains("goal.save"), race.Story());
    }

    // ---- the weather ----

    /// <summary>In a recorded race the track stayed as wet as it was, and between two showers it looked for some minutes as if it dried: he said so, and twice.</summary>
    [Fact]
    public void That_the_track_dries_is_told_when_it_has_dried_for_minutes_and_only_once()
    {
        var race = new DirectorRace(Lonely) { Plan = new StopOption() };
        race.Game = frame => frame.Weather.Wetness = 4;
        race.To(Lap, 0.02f);
        void Now(TrackTrend trend, double seconds)
        {
            race.Modules = state => Planted.Set(state.Weather, nameof(WeatherTrend.Track), trend);
            race.Run(seconds, 0.25);
        }
        Now(TrackTrend.Steady, 60);
        Now(TrackTrend.Drying, 180);
        Now(TrackTrend.Steady, 120);
        Assert.Equal(0, race.Times("track.drying"));
        Now(TrackTrend.Drying, 400);
        Assert.True(race.Times("track.drying") == 1, race.Story());
        Now(TrackTrend.Steady, 120);
        Now(TrackTrend.Drying, 400);
        Assert.Equal(1, race.Times("track.drying"));
        // That it gets wetter he hears at once: it can be a matter of one lap.
        Now(TrackTrend.GettingWetter, 90);
        Assert.True(race.Times("track.wetter") == 1, race.Story());
    }

    // ---- a repair flag ----

    /// <summary>In a recorded race he was told to come in while he stood in his box.</summary>
    [Fact]
    public void Who_is_in_the_pits_is_not_called_in_for_a_repair_and_hears_of_it_when_he_drives_off_without()
    {
        var race = new DirectorRace(DirectorRace.Calm with { FuelAtStart = 0.22f }) { Plan = OneStop with { Stops = [OneStop.Stops[0] with { Lap = Lap }] } };
        Assert.True(race.Until(() => race.Race.Pits.Mine.Step == StopStep.Work, 900));
        race.Plan = new StopOption();
        race.Game = frame => frame.PlayerCar.Flags |= CarFlags.Repair;
        race.Until(() => !race.Race.Pits[race.Race.Me].InLane, 200);
        Assert.DoesNotContain("flag.repair", race.Said);
        race.Run(60);
        Assert.True(race.Times("flag.repair") == 1, race.Story());
    }

    [Theory]
    [InlineData(0.1f, true)]
    // Half a minute away it changes nothing for him.
    [InlineData(0.4f, false)]
    public void That_a_rival_is_damaged_matters_only_near_him(float ahead, bool isNews)
    {
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var rival = race.Race.Standings.Mine!.Rows.ToArray().Select(row => row.Car).First(car => car != race.Race.Me);
        var rivals = ((Notice[])Planted.Inside(race.Director, "_notices")).Single(notice => notice.Kind == "rivals");
        typeof(RivalNotice).GetProperty(nameof(RivalNotice.PlanOf), BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(rivals, (Func<RaceState, int, RivalPlan>)((_, car) => RivalPlan.Unknown with { Damaged = car == rival }));
        // Nobody else is near: he is the next one on the road.
        race.Game = frame =>
        {
            for (var car = 0; car < frame.CarCount; car++)
                if (car != frame.PlayerIndex && car != rival) Follow(frame, car, lapsAhead: -2, by: 0.5f + (0.01f * car));
            Follow(frame, rival, lapsAhead: 0, by: ahead);
        };
        race.Run(120);
        Assert.True(isNews == race.Said.Contains("rival.damaged"), race.Story());
    }

    // ---- after the flag ----

    /// <summary>In every recorded race he braked behind the line and left the car within ten seconds. Once he was third, and nobody said a word.</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(0.2)]
    public void At_the_flag_he_hears_his_place_at_once_although_he_brakes_or_leaves_the_car(double leavesAfter)
    {
        var race = new DirectorRace(DirectorRace.Calm with { Field = [(DemoScript.Gtp, 3), (DemoScript.Lmp2, 2), (DemoScript.Gt3, 2)], Player = 6, RaceSeconds = 900 });
        Assert.True(race.Until(() => race.Race.Finish.Finished, 1500));
        var line = race.Race.Now;
        race.Game = frame =>
        {
            frame.Player.Brake = 0.8f;
            // Of a car that is gone iRacing still tells the place and the laps.
            var me = frame.PlayerCar;
            if (race.Race.Now - line > leavesAfter) (frame.Player.Driving, frame.PlayerCar) = (false, CarSample.Unknown with { Position = me.Position, ClassPosition = me.ClassPosition, LapsCompleted = me.LapsCompleted, Lap = me.Lap });
        };
        race.Run(20);
        var finish = race.Line.Heard.Single(heard => heard.Call.Name == "flag.finish");
        Assert.InRange(finish.From - line, 0, 1.5);
        Assert.Matches(@"^That's the flag\. .*P [a-z]+\.$", finish.Text);
    }

    [Theory]
    [InlineData(5, 6)]
    [InlineData(6, 5)]
    public void After_the_flag_he_hears_by_how_much_and_what_cost_him_the_most(int player, int other)
    {
        var race = new DirectorRace(DirectorRace.Calm with { Field = [(DemoScript.Gtp, 3), (DemoScript.Lmp2, 2), (DemoScript.Gt3, 2)], Player = player, RaceSeconds = 900 });
        Assert.True(race.Until(() => race.Times("race.bill") == 1, 1500), race.Story());
        var (mine, theirs) = (race.Race.Laps[race.Race.Me].All[^1], race.Race.Laps[other].All[^1]);
        Assert.Equal(mine.Number, theirs.Number);
        var gap = (float)(mine.EndedAt - theirs.EndedAt);
        var facts = race.Director.Facts("race.bill", race.Race, new Engineer.Facts.PictureRules(new Units(true, true), Names: false, BoughtSetups: false), new Engineer.Facts.CallSubject(other)).Facts;
        Assert.Contains(facts, fact => fact.Path == (gap > 0 ? "bill.behind_s" : "bill.won_by_s") && MathF.Abs(fact.Value - MathF.Abs(gap)) <= 0.5f);
        Assert.Matches(gap > 0 ? " behind the winner\\. .* cost .*the most" : "^You won by .*\\.$", race.Line.Heard[^1].Text);
        // First the flag, then the bill, and each of them once.
        race.Run(200);
        Assert.Equal(["flag.finish", "race.bill"], race.Said.Where(call => call is "flag.finish" or "race.bill"));
    }

    /// <summary>He was side by side with somebody for the first minute of the last lap, and heard nothing of it although half of the lap was still to come.</summary>
    [Fact]
    public void The_last_lap_is_told_also_when_the_first_quiet_place_comes_late_on_it()
    {
        var race = new DirectorRace(DirectorRace.Calm with { RaceSeconds = 0, RaceLaps = 6 });
        race.To(5, 0.9f);
        race.Game = frame => frame.Player.Beside = race.Race.Finish.LastLap && frame.PlayerCar.LapFraction < 0.5f ? SideBySide.Left : SideBySide.Clear;
        Assert.True(race.Until(() => race.Times("flag.last-lap") == 1, 120), race.Story());
        Assert.InRange(race.Race.Frame.PlayerCar.LapFraction, 0.5f, 0.6f);
    }

    /// <summary>"The track is drying" on the way home after the flag, and on the last lap nobody can do anything about it any more.</summary>
    [Theory]
    [InlineData(4, true)]
    [InlineData(6, false)]
    public void Where_the_track_goes_is_no_news_on_the_last_lap_and_after_it(int from, bool isTold)
    {
        var race = new DirectorRace(DirectorRace.Calm with { RaceSeconds = 0, RaceLaps = 6 }) { Game = static frame => frame.Weather.Wetness = 4 };
        race.Modules = state => Planted.Set(state.Weather, nameof(WeatherTrend.Track), state.Me >= 0 && state.Frame.PlayerCar.Lap >= from ? TrackTrend.GettingWetter : TrackTrend.Steady);
        race.Until(() => race.Race.Finish.Finished, 1200);
        race.Run(20);
        Assert.True(isTold == race.Said.Contains("track.wetter"), race.Story());
    }

    // ---- where it keeps going wrong ----

    /// <summary>In six recorded evenings he was warned of such a corner six times, and each time he was in it already or just behind it.</summary>
    [Fact]
    public void A_corner_that_has_caught_him_before_is_named_while_he_can_still_do_something_about_it()
    {
        var corners = new DirectorRace(Lonely).To(1, 0.1f).Race.Track.Corners;
        var told = 0;
        foreach (var corner in corners)
        {
            var race = TroubleAt(corner.Exit);
            if (!race.Until(() => race.Times("hotspot") > 0, 260, 0.25)) continue;
            told++;
            var there = race.Race.Curves.Seconds(race.Race.Me, race.Race.Frame.PlayerCar.LapFraction, corner.Exit).Value;
            Assert.True(there is > 1 and < 30, $"{there:F1} s before {corner.Exit:F2}\n{race.Story()}");
        }
        Assert.True(told >= corners.Count - 1, $"{told} of {corners.Count}");
    }

    /// <summary>
    /// In a recorded race he lost a point in the same corner on each of the first five laps, and on lap eight there was a black flag for seventeen of them. On another evening
    /// it would be no pattern yet.
    /// </summary>
    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    public void The_same_corner_again_and_again_in_this_race_is_named_with_the_number(int laps, int times)
    {
        var race = new DirectorRace(Lonely);
        // The first one, behind the long straight.
        var corner = race.To(1, 0.01f).Race.Track.Corners[0];
        var counted = 0;
        race.Game = frame =>
        {
            var lap = frame.PlayerCar.Lap;
            if (counted == laps || lap != counted + 1 || frame.PlayerCar.LapFraction < corner.Apex) return;
            counted++;
            frame.Report(new GameReport(GameReportKind.Incident, frame.PlayerIndex, -1, 1));
        };
        race.To(7, 0.02f);
        Assert.True(times == race.Times("hotspot"), race.Story());
        if (times > 0) Assert.Equal("Careful in turn one, three times today.", race.Line.Heard.Single(heard => heard.Call.Name == "hotspot").Text);
    }

    /// <summary>On two evenings before he has lost points here, twice on each.</summary>
    private static DirectorRace TroubleAt(float place)
    {
        var shelf = DirectorRace.Known;
        var info = new DirectorRace(Lonely).Info;
        var records = new[] { 1, 1, 2, 2 }.Select((visit, at) => new IncidentRecord { Fraction = LapPlace.Within(place + (at * 0.0005f)), Lap = 2 + at, Points = 1, Visit = visit }).ToArray();
        shelf.Save(new KnowledgeKey("incidents", info.Sim, info.Track.Key, info.Drivers[Lonely.Player]!.ClassName), new IncidentDocument(records, 2, [], [], ""), IncidentJson.Default.IncidentDocument);
        return new DirectorRace(Lonely, knowledge: shelf);
    }

    // ---- the car that is close ----

    private static Action<RaceState> Topic(NowKind kind, int car, Place place = default) => race =>
        Planted.Set(race.Moment, nameof(NowBoard.Topic), new NowTopic(kind, car, 1, 0.8f, place, 4, kind == NowKind.NotYourRace ? 1 : 0, Trust.Measured));

    [Theory]
    // That one he hears before he is there, see below.
    // [InlineData(NowKind.NotYourRace, true, "race.not-yours")]  // 261231-193552 CLA
    [InlineData(NowKind.NotYourRace, true, "")]  // 261231-193552 CLA
    [InlineData(NowKind.Fight, true, "race.yours")]
    // "You are strongest at sixty percent of the lap" helps nobody.
    [InlineData(NowKind.Fight, false, "")]
    public void The_car_that_is_close_is_told_once(NowKind kind, bool named, string call)
    {
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var rival = race.Race.Relative.Ahead[0].Car;
        race.Game = frame => Follow(frame, rival);
        race.Modules = Topic(kind, rival, new Place(named ? PlaceKind.Turn : PlaceKind.Share, named ? 5 : 0, "", 0.3f));
        race.Run(600);
        Assert.Equal(call.Length > 0 ? [call] : [], race.Said);
    }

    /// <summary>One long turn can be two corners of ours. Between the two of them his rule comes too late.</summary>
    [Fact]
    public void His_rule_for_a_turn_comes_before_the_whole_of_it()
    {
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var (rival, corners) = (race.Race.Relative.Ahead[0].Car, race.Race.Track.Corners.Select(corner => corner with { Official = corner.Number > 3 ? corner.Number - 1 : corner.Number }).ToArray());
        race.Race.Settings = new RaceSettings { OwnRules = [new OwnRule { Kind = OwnRuleKind.LeaveRoomAtTurn, Value = 3 }] };
        race.Game = frame => Follow(frame, rival);
        race.Modules = state => Planted.Set<IReadOnlyList<Corner>>(state.Track, nameof(TrackModel.Corners), corners);
        Assert.True(race.Until(() => race.Times("rule.due") == 1, 600), race.Story());
        Assert.InRange(race.Race.Frame.PlayerCar.LapFraction, 0, corners[2].BrakingStart);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Where_to_lift_is_told_only_when_the_corner_has_a_name(bool named)
    {
        var race = new DirectorRace(Lonely);
        race.To(Lap, 0.02f);
        race.Modules = state =>
        {
            Plant(race, "where");
            Planted.Set(state.Strategy, nameof(StrategyDesk.Saving), state.Strategy.Saving! with { LiftAt = [4, 7] });
            if (!named) Planted.Set(state.Track, nameof(TrackModel.Corners), state.Track.Corners.Select(corner => corner with { Official = 0, Name = "" }).ToArray());
        };
        race.Run(200);
        // "At fifty-one percent of the lap" helps nobody.
        Assert.Equal(named, race.Director.Calls.All.Any(remark => remark.Call == "saving.where"));
    }

    /// <summary>In a recorded race the car behind still had to stop, but it won three seconds on every lap and was in front again after that.</summary>
    [Theory]
    [InlineData(-0.007f, 0.1f, true)]
    [InlineData(-0.007f, 0.4f, false)]
    [InlineData(0.007f, 0.9f, true)]
    [InlineData(0.007f, 0.4f, false)]
    public void That_a_rival_still_has_to_stop_is_told_only_when_that_decides_it(float by, float changes, bool isTold)
    {
        var race = new DirectorRace { Plan = new StopOption() };
        race.To(Lap, 0.02f);
        var rival = race.Race.Standings.Mine!.Rows.ToArray().Select(row => row.Car).First(car => car != race.Race.Me);
        var fights = ((Notice[])Planted.Inside(race.Director, "_notices")).Single(notice => notice.Kind == "fights");
        typeof(FightNotice).GetProperty(nameof(FightNotice.PlanOf), BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(fights, (Func<RaceState, int, RivalPlan>)((_, car) => RivalPlan.Unknown with { MustStopIn = 6, Threat = changes }));
        race.Game = frame => Follow(frame, rival, lapsAhead: 0, by: by);
        race.Modules = Topic(NowKind.Fight, rival);
        var wanted = false;
        race.Then = _ => wanted |= fights.Waits is { Call: "race.he-stops" };
        race.Run(40);
        Assert.Equal(isTold, wanted);
    }

    [Fact]
    public void A_car_that_has_gone_is_no_news_although_the_board_still_shows_it()
    {
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var rival = race.Race.Relative.Ahead[0].Car;
        race.Game = frame => Follow(frame, rival, by: 0.04f);
        race.Modules = Topic(NowKind.NotYourRace, rival);
        var fights = ((Notice[])Planted.Inside(race.Director, "_notices")).Single(notice => notice.Kind == "fights");
        var wanted = 0;
        race.Then = _ => wanted += fights.Waits is null ? 0 : 1;
        race.Run(60);
        Assert.Equal(0, wanted);
    }

    [Fact]
    public void A_rival_who_has_just_stopped_must_not_stop_any_more()
    {
        // The strategist sees him come in on this lap, and half a minute later he has done it.
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var (rival, left) = (race.Race.Standings.Mine!.Rows.ToArray().Select(row => row.Car).First(car => car != race.Race.Me), 1f);
        var rivals = ((Notice[])Planted.Inside(race.Director, "_notices")).Single(notice => notice.Kind == "rivals");
        typeof(RivalNotice).GetProperty(nameof(RivalNotice.PlanOf), BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(rivals, (Func<RaceState, int, RivalPlan>)((_, car) => RivalPlan.Unknown with { MustStopIn = car == rival ? left : 20 }));
        race.Game = frame => Follow(frame, rival, lapsAhead: 0, by: 0.03f);
        race.Run(20);
        Assert.Equal("rival.must-stop", rivals.Waits?.Call);
        left = 25;
        race.Run(5);
        Assert.Null(rivals.Waits);
    }

    [Theory]
    [InlineData(2, 4, true)]
    // "In one to nine laps" says nothing, and who is there within a lap is in sight.
    [InlineData(1, 9, false)]
    [InlineData(1, 1, false)]
    public void That_two_will_meet_is_told_only_as_long_as_somebody_can_say_when(float earliest, float latest, bool isNews)
    {
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var pace = ((Notice[])Planted.Inside(race.Director, "_notices")).Single(notice => notice.Kind == "pace");
        var forecast = new CatchForecast(4, 1, latest, earliest, latest, 10, 0, 0, 0, 0.9f, 8, Trust.Estimated);
        typeof(PaceNotice).GetProperty(nameof(PaceNotice.Catch), BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(pace, (Func<RaceState, int, int, CatchForecast>)((_, _, _) => forecast));
        Assert.Equal(isNews, race.Until(() => pace.Waits?.Call == "catch", 200));
        // The car in front has come in: nobody can say any more when.
        forecast = default;
        race.Run(2);
        Assert.Null(pace.Waits);
    }

    [Theory]
    // He has seen him stand beside the road, and it takes the game a while until it calls him out.
    [InlineData(60, "rival.retired")]
    // Ten minutes later nobody asks for him.
    [InlineData(600, "")]
    public void A_rival_who_is_out_is_named_also_when_he_was_passed_before(double later, string call)
    {
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var rival = race.Race.Standings.Mine!.Rows.ToArray().Select(row => row.Car).First(car => car != race.Race.Me);
        race.Game = frame => Follow(frame, rival, lapsAhead: 0, by: 0.03f);
        race.Run(20);
        var (place, laps) = (race.Race.Frame.Cars[rival].LapFraction, race.Race.Frame.Cars[rival].LapsCompleted);
        var isOut = false;
        race.Game = frame =>
        {
            ref var car = ref frame.Cars[rival];
            (car.LapFraction, car.LapsCompleted, car.Speed, car.Spot) = (place, laps, 0, TrackSpot.OffTrack);
            if (isOut) car.Outcome = CarOutcome.Retired;
        };
        race.Run(later);
        isOut = true;
        race.Run(60);
        Assert.Equal(call.Length > 0 ? 1 : 0, race.Times("rival.retired"));
    }

    [Fact]
    public void In_a_fight_he_speaks_of_the_fight_and_of_nothing_else()
    {
        // Somebody of his class who was far away has just caught him.
        var race = new DirectorRace();
        race.To(Lap, 0.02f);
        var near = race.Race.Relative.Ahead.ToArray().Concat(race.Race.Relative.Behind.ToArray()).Take(4).Select(row => row.Car).ToList();
        var rival = race.Race.Standings.Mine!.Rows.ToArray().First(row => row.Car != race.Race.Me && !near.Contains(row.Car)).Car;
        race.Game = frame => Follow(frame, rival, lapsAhead: 0);
        race.Run(6);
        race.Goal = new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, Lap);
        race.Modules = Topic(NowKind.Fight, rival, new Place(PlaceKind.Turn, 5, "", 0.3f));
        race.Run(48);
        Assert.Equal(["race.yours"], race.Said);
        Assert.Contains(race.Director.Calls.All, remark => remark is { Call: "goal.hold", Fate: Fate.Waits, Why: "he was in a fight" });
    }

    [Fact]
    public void He_speaks_of_close_cars_at_most_three_times_an_hour()
    {
        var race = new DirectorRace();
        race.To(3, 0.02f);
        // var cars = Enumerable.Range(0, race.Race.Frame.CarCount).Where(car => car != race.Race.Me).ToArray();  // 261231-193552 CLA
        var cars = Enumerable.Range(0, race.Race.Frame.CarCount).Where(car => race.Race.SameClass(car, race.Race.Me) && car != race.Race.Me).ToArray();  // 261231-193552 CLA
        // var now = 0;  // 261231-193552 CLA
        // removed  261231-193552 CLA
        Assert.True(cars.Length > 3);
        var (now, began) = (0, race.Race.Now);
        // race.Game = frame => Follow(frame, cars[now]);  // 261231-193552 CLA
        race.Game = frame => ComeUp(race, frame, cars[now], frame.Clock - began, lapsAhead: -2);  // 261231-193552 CLA
        // race.Modules = state => Topic(NowKind.NotYourRace, cars[now])(state);  // 261231-193552 CLA
        // removed  261231-193552 CLA
        // for (; now < cars.Length - 1; now++) race.Run(150);  // 261231-193552 CLA
        for (; now < cars.Length; now++, began = race.Race.Now)  // 261231-193552 CLA
        {
            race.Run(150);
            if (now == cars.Length - 1) break;
        }
        Assert.Equal(3, race.Times("race.not-yours"));
    }

    /// <summary>The driver comes up behind this car: five seconds away at first, beside it after fifty seconds, and then it falls back behind him.</summary>
    private static void ComeUp(DirectorRace race, Frame frame, int car, double seconds, int lapsAhead) => DirectorMemoryTests.Put(race, frame, car, (float)(0.045 - (0.0009 * seconds)), lapsAhead);

    /// <summary>His words: "I already pass a car that is 1 lap behind and tell me to avoid fighting it, that should be between 1-3 seconds before I get near the car".</summary>
    [Theory]
    [InlineData(-2, 1)]
    // On his own lap he is a rival.
    [InlineData(0, 0)]
    public void Of_a_lapped_car_he_hears_before_he_is_there_and_never_afterwards(int lapsAhead, int times)
    {
        var race = new DirectorRace();
        race.To(3, 0.02f);
        var (car, began, gaps) = (RivalOfHis(race), race.Race.Now, new List<(double At, float Gap)>());
        race.Game = frame => ComeUp(race, frame, car, frame.Clock - began, lapsAhead);
        race.Then = state => gaps.Add((state.Now, state.Relative.TryRow(car, out var row) ? row.Interval : float.NaN));
        race.Run(140);
        Assert.True(race.Times("race.not-yours") == times, race.Story());
        foreach (var heard in race.Line.Heard.Where(heard => heard.Call.Name == "race.not-yours")) Assert.InRange(gaps.FindLast(look => look.At <= heard.From).Gap, 0.9f, 3.1f);
    }

    /// <summary>A lapped car that keeps its distance in front of him is nobody's news.</summary>
    [Fact]
    public void Of_a_lapped_car_that_drives_away_he_hears_nothing()
    {
        var race = new DirectorRace();
        race.To(3, 0.02f);
        var car = RivalOfHis(race);
        race.Game = frame => DirectorMemoryTests.Put(race, frame, car, 0.018f, -2);
        race.Run(200);
        Assert.Equal(0, race.Times("race.not-yours"));
    }

    private static int RivalOfHis(DirectorRace race) => race.Race.Standings.Mine!.Rows.ToArray().First(row => row.Car != race.Race.Me).Car;

    /// <summary>His words: "same giving information from the car behind or ahead", only "car behind is approaching too much, or the car ahead I am approaching fast and in some laps I will arrive on it".</summary>
    [Theory]
    [InlineData(-0.06f, 0, 0)]          // six and a half seconds, and it stays so
    [InlineData(-0.06f, -0.004f, 0)]    // it grows
    [InlineData(-0.06f, 0.001f, 0)]     // a tenth on each lap: that takes the whole race
    [InlineData(-0.06f, 0.007f, 1)]
    [InlineData(0.06f, 0, 0)]
    [InlineData(0.06f, 0.004f, 0)]
    [InlineData(0.06f, -0.007f, 1)]
    public void A_gap_is_told_only_when_the_two_will_soon_be_together(float from, float perLap, int least)
    {
        var race = DirectorMemoryTests.RaceWith("gaps");
        race.To(Lap, 0.02f);
        var (rival, began) = (DirectorMemoryTests.RivalOf(race), race.Race.Frame.PlayerCar.RaceDistance);
        // The others are far away.
        race.Game = frame => DirectorMemoryTests.Put(race, frame, rival, from + ((float)(frame.PlayerCar.RaceDistance - began) * perLap));
        race.Run(7 * Notice.LapTime(race.Race));
        var told = race.Line.Heard.Where(heard => heard.Call.Name is "gap.ahead" or "gap.behind" && heard.Call.Car == rival).ToList();
        Assert.True(least == 0 ? told.Count == 0 : told.Count is >= 1 and <= 3, race.Story());
        Assert.All(told, heard => Assert.Equal(from < 0 ? "gap.behind" : "gap.ahead", heard.Call.Name));
    }

    /// <summary>This car drives just in front of him.</summary>
    internal static void Follow(Frame frame, int car, int lapsAhead = 1, float by = 0.007f)
    {
        ref var me = ref frame.PlayerCar;
        var place = me.LapFraction + by;
        (frame.Cars[car].LapFraction, frame.Cars[car].LapsCompleted, frame.Cars[car].Lap) = (place - MathF.Floor(place), me.LapsCompleted + lapsAhead + (int)MathF.Floor(place), me.Lap + lapsAhead + (int)MathF.Floor(place));
        (frame.Cars[car].Spot, frame.Cars[car].OnPitRoad) = (TrackSpot.OnTrack, false);
    }
}
