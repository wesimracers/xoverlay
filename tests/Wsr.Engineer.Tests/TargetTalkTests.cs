using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>What the engineer says about a target lap: invented drivers with one fault each, against a coach who drives at the limit of the car.</summary>
public sealed class TargetTalkTests
{
    private static readonly TargetTurn[] Limit = TargetStage.AtTheLimit();
    private static readonly TargetLap Coach = TargetStage.Lap(Limit);
    private static readonly PictureRules Rules = new(new Units(true, true), Names: true, BoughtSetups: false);

    /// <summary>A practice on the invented circuit, with its corners numbered as we count them, and the engineer beside it.</summary>
    private sealed class Evening
    {
        private readonly TargetStage _stage;
        private readonly Random _luck = new(1);

        public Evening(TargetLap? target = null, Action<AppSettings>? set = null, SessionKind kind = SessionKind.Practice)
        {
            _stage = new TargetStage(perSecond: 20, change: info => info with { Sessions = [new SessionItem(0, kind, "Session", double.NaN, -1)] });
            Settings.Engineer.TalkLevel = TalkLevel.Talkative;
            set?.Invoke(Settings);
            Race.Settings = Settings.Race;
            Race.Target.Choose(target);
            Director = new Director(Line, new StageDesk(), () => Settings);
        }

        public AppSettings Settings { get; } = new();
        public StageLine Line { get; } = new();
        public Director Director { get; }
        public RaceState Race => _stage.Race;
        /// <summary>After the engineer has looked.</summary>
        public Action? Then { get; set; }
        /// <summary>What the game shows otherwise.</summary>
        public Action<Frame> Game { set => _stage.Edit = value; }
        public IEnumerable<(string Text, Call Call)> Coached => Line.Heard.Where(heard => heard.Call.Name is "target.corner" or "coach").Select(heard => (heard.Text, heard.Call));

        /// <param name="spread">See <see cref="TargetStage.Human"/>.</param>
        public Evening Drive(TargetTurn[] driver, int laps, float spread = 0.3f, float weight = 1)
        {
            for (var lap = 0; lap < laps; lap++) _stage.Drive(TargetStage.Lap(TargetStage.Human(driver, _luck, spread), weight), each: _ => Look());
            return this;
        }

        private void Look()
        {
            // An invented circuit has no official numbers.
            var corners = Race.Track.Corners;
            if (corners.Count > 0 && corners[0].Official == 0) Planted.Set<IReadOnlyList<Corner>>(Race.Track, nameof(TrackModel.Corners), [.. corners.Select(corner => corner with { Official = corner.Number })]);
            Line.Step(Race.Now);
            Director.Watch(Race);
            Then?.Invoke();
        }

        /// <summary>He asks and hears the answer.</summary>
        public string Ask(string question, Language language = Language.English) => Answer(question, language).Text;

        public (double From, double Until, string Text, Call Call) Answer(string question, Language language = Language.English)
        {
            Assert.True(Director.Handle(Hearing.Understand(question, language), Race), question);
            var before = Line.Heard.Count;
            for (var end = Race.Now + 30; Race.Now < end && Line.Heard.Skip(before).All(heard => !heard.Call.Name.StartsWith("answer.", StringComparison.Ordinal));) Drive(Limit, 1);
            return Line.Heard[before..].First(heard => heard.Call.Name.StartsWith("answer.", StringComparison.Ordinal));
        }
    }

    // ---- on his own, in practice ----

    /// <summary>The proof that is wanted: exactly this corner, this reason and the right size, and nothing else.</summary>
    [Theory]
    [InlineData("brakes earlier", 2, "in turn three. The target brakes fifteen metres later.")]
    [InlineData("slower inside", 6, "in turn seven. The target carries more speed.")]
    [InlineData("throttle later", 8, "in turn nine. The target's on the throttle twenty metres earlier.")]
    [InlineData("lower gear", 7, "in turn eight. The target uses third gear.")]
    public void He_names_the_one_corner_that_costs_time_with_its_reason_and_its_size(string fault, int turn, string words)
    {
        var driver = fault switch
        {
            "brakes earlier" => TargetStage.BrakesEarlierAsHard(Limit, turn), "slower inside" => TargetStage.SlowerInside(Limit, turn), "throttle later" => TargetStage.ThrottleLater(Limit, turn), _ => TargetStage.LowerGear(Limit, turn),
        };
        var evening = new Evening(Coach).Drive(driver, 20);
        var truth = TargetStage.Lap(driver).Time - Coach.Time;
        Assert.All(evening.Coached, heard =>
        {
            Assert.EndsWith(" " + words, heard.Text, StringComparison.Ordinal);
            Assert.Equal(truth, heard.Call.Line!.Facts.First(fact => fact.Path == "target_corner.lost_s").Value, 0.1f);
        });
        // Not on every lap the same.
        Assert.InRange(evening.Coached.Count(), 1, 3);
    }

    [Fact]
    public void Whoever_drives_like_the_target_hears_nothing_about_corners()
    {
        Assert.Empty(new Evening(Coach).Drive(Limit, 14).Coached);
    }

    [Fact]
    public void His_own_best_lap_is_spoken_of_as_his()
    {
        var evening = new Evening().Drive(Limit, 4, spread: 0);
        evening.Race.Target.Choose(evening.Race.Target.Own);
        evening.Drive(TargetStage.BrakesEarlierAsHard(Limit, 2), 12);
        Assert.NotEmpty(evening.Coached);
        Assert.All(evening.Coached, heard => Assert.Matches("in turn three. You braked (ten|fifteen) metres later on your best.$", heard.Text));
        Assert.All(evening.Coached, heard => Assert.False(heard.Call.Facts.StaysHere));
    }

    /// <summary>In a race he drives his own race. Then only his own best passes count, and only for those who want to hear a lot.</summary>
    [Theory]
    [InlineData(SessionKind.Race)]
    [InlineData(SessionKind.Qualifying)]
    public void Outside_of_practice_nobody_teaches_him_the_target(SessionKind kind) =>
        Assert.DoesNotContain(new Evening(Coach, kind: kind).Drive(TargetStage.SlowerInside(Limit, 6), 10).Coached, heard => heard.Call.Name == "target.corner");

    /// <summary>With ticks before every corner he has the long straights, and never talks into them.</summary>
    [Fact]
    public void He_does_not_talk_into_the_ticks()
    {
        var evening = new Evening(Coach, settings => (settings.Race.Target.Sound, settings.Race.Target.OnlyTheWorst, settings.Race.Target.Pace) = (true, false, CuePace.LikeTheTarget));
        var into = new List<string>();
        var talks = 0;
        evening.Then = () =>
        {
            var (race, speaks) = (evening.Race, evening.Line.State == LineState.Speaking);
            if (speaks) talks++;
            if (speaks && race.Target.Next is { Kind: CueKind.Brake } cue && cue.At - race.Now < CueCaller.Lead && cue.At > race.Now) into.Add($"{cue.Corner} at {race.Now:0.0}");
        };
        evening.Drive(TargetStage.SlowerInside(Limit, 6), 16);
        Assert.True(talks > 40 && evening.Coached.Any(), $"{talks}");
        Assert.Empty(into);
    }

    // ---- when he is asked ----

    [Theory]
    [InlineData(Language.English, "Where am I losing time?", "in turn seven. The target carries more speed")]
    [InlineData(Language.English, "Compare me with the target.", "most of all in turn seven.")]
    [InlineData(Language.English, "How does he take turn seven?", "The target carries more speed through the middle")]
    [InlineData(Language.English, "And how does he take turn two?", "The target uses fourth gear and takes it much like you.")]
    [InlineData(Language.English, "How does he take turn 30?", "I can't compare that corner.")]
    [InlineData(Language.Brazil, "Onde eu tô perdendo tempo?", "na curva sete. A referência leva mais velocidade no meio.")]
    [InlineData(Language.Portugal, "Como é que ele faz a curva sete?", "A referência leva mais velocidade no meio, em terceira velocidade.")]
    [InlineData(Language.Spain, "Compárame con la referencia.", "sobre todo en la curva siete.")]
    [InlineData(Language.LatinAmerica, "¿Dónde pierdo tiempo?", "en la curva siete. La referencia lleva más velocidad en el centro.")]
    public void He_answers_without_a_brain(Language language, string question, string words)
    {
        var evening = new Evening(Coach, settings => settings.Engineer.Language = language.Code()).Drive(TargetStage.SlowerInside(Limit, 6), 8);
        Assert.Contains(words, evening.Ask(question, language), StringComparison.Ordinal);
    }

    /// <summary>He watches his lap in the replay of the game. What he asks about then is that moment, but a target lap belongs to the laps of today.</summary>
    [Fact]
    public async Task Beside_a_replay_he_hears_the_same_about_his_target_lap()
    {
        var evening = Against(bought: false, allowed: false);
        evening.Race.OnScreen = new TargetStage(perSecond: 20).Race;
        Assert.Contains("in turn seven. The target carries more speed", evening.Ask("Where am I losing time?"), StringComparison.Ordinal);
        Assert.Contains("most of all in turn seven.", evening.Ask("Compare me with the target."), StringComparison.Ordinal);
        Assert.Contains("The target carries more speed through the middle", evening.Ask("How does he take turn seven?"), StringComparison.Ordinal);
        var asked = await Knowledge.Everything.LookUpAsync(new ToolCall("c1", "compare_target", """{"corner":0}"""), evening.Race, Rules, default);
        Assert.Equal("more_speed_inside", Text(asked, "target_corner_1.cause"));
    }

    /// <summary>With a heavy car he is slower in every corner. He hears that first, and then only what one corner costs on top of it.</summary>
    [Fact]
    public async Task What_is_lost_everywhere_is_told_apart_from_the_corner_that_costs_more()
    {
        var evening = new Evening(Coach).Drive(TargetStage.SlowerInside(TargetStage.AtTheLimit(1.05f), 6), 8, weight: 1.05f);
        var sheet = await LookUp(evening.Race, 0);
        Assert.Equal("everywhere", Text(sheet, "against_target.most"));
        // Together they are the whole difference, but for the corners that are not worth a word.
        var corners = sheet.Facts.Where(fact => fact.Path.StartsWith("target_corner_", StringComparison.Ordinal) && fact.Path.EndsWith(".lost_s", StringComparison.Ordinal)).Sum(fact => fact.Value);
        Assert.Equal(Value(sheet, "against_target.lost_s"), Value(sheet, "against_target.lost_everywhere_s") + corners, 0.25f);
        // The same number as on the page.
        Assert.Equal(evening.Race.Target.Worst[0].Worth, Value(sheet, "target_corner_1.lost_s"), 0.051f);
        Assert.Matches("(six|seven) tenths .*everywhere, .*(three|four) tenths more in turn seven.$", evening.Ask("Where am I losing time?").ToLowerInvariant());
        Assert.Matches("^You lose one point three.*, (six|seven) tenths of it a little everywhere.$", evening.Ask("Compare me with the target."));
        Assert.Equal("In turn six you lose no more than elsewhere.", evening.Ask("Where am I losing time in turn six?"));
    }

    [Fact]
    public void Without_a_target_or_enough_laps_he_says_what_is_missing()
    {
        var evening = new Evening().Drive(Limit, 1);
        Assert.Equal("You have no target lap for this car here yet.", evening.Ask("Compare me with the target"));
        evening = new Evening(Coach).Drive(Limit, 1);
        Assert.Matches("I need (two|three) laps without a mistake to compare", evening.Ask("Compare me with the target"));
        Assert.Matches("I need .* without a mistake to compare that", evening.Ask("How does he take turn seven?"));
        // One of the coach's laps is as good as the coach.
        evening.Drive(Limit, 6, spread: 0);
        Assert.Equal("You're as quick as the target.", evening.Ask("Compare me with the target"));
        Assert.Equal("Nowhere. You're as quick as the target.", evening.Ask("Where am I losing time?"));
    }

    // ---- what a brain gets ----

    /// <summary>A lap of the coach that the driver has bought, and a driver who is slow in turn seven.</summary>
    private static Evening Against(bool bought, bool allowed)
    {
        var lap = new TargetLap(Coach.Length, Coach.Seconds.ToArray(), Coach.Throttle.ToArray(), Coach.Brake.ToArray(), Coach.Gear.ToArray()) { Speed = Coach.Speed, Source = TargetSource.LapFile, Driver = "Test Coach", Bought = bought };
        return new Evening(lap, settings => settings.Race.Target.BoughtAllowed = allowed).Drive(TargetStage.SlowerInside(Limit, 6), 8);
    }

    private static async Task<FactSheet> LookUp(RaceState race, int corner) =>
        await Lookups.AnswerAsync(new ToolCall("c1", "compare_target", $"{{\"corner\":{corner}}}"), race, Rules, default);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task A_brain_can_look_up_every_corner_of_a_lap_that_is_open(bool bought, bool allowed)
    {
        var evening = Against(bought, allowed);
        var (race, picture) = (evening.Race, RacePicture.Whole(evening.Race, Rules));
        Assert.Equal((false, "another_lap"), (picture.StaysHere, Text(picture, "against_target.is")));
        Assert.Contains("\"against_target\"", picture.ToJson(), StringComparison.Ordinal);
        var (all, one, none) = (await LookUp(race, 0), await LookUp(race, 7), await LookUp(race, 30));
        Assert.Equal(("turn 7", "more_speed_inside"), (Text(all, "target_corner_1.where"), Text(all, "target_corner_1.cause")));
        Assert.Equal(("turn 7", 8f, 3f), (Text(one, "target_corner.where"), Value(one, "target_corner.faster_inside_kmh"), Value(one, "target_corner.gear")), (wanted, found) =>
            wanted.Item1 == found.Item1 && MathF.Abs(wanted.Item2 - found.Item2) <= 1 && wanted.Item3 == found.Item3);
        Assert.Equal("unknown_corner", Text(none, "problem.why"));
        // What it says about it gets through the check, and the wrong way round it does not.
        foreach (var (sentence, isRight) in (ReadOnlySpan<(string, bool)>)[("You lose {target_corner_1.lost_s} {target_corner_1.where}, the target carries more speed there.", true), ("The target takes it in {target_corner_1.gear}.", true), ("You gain {target_corner_1.lost_s} {target_corner_1.where}.", false),
            ("You're quicker than the target {target_corner_1.where}.", false), ("The target is slower {target_corner_1.where}.", false)])
        {
            var check = new SentenceCheck(Language.English, picture.Join(all), "Where am I losing time?").Check(sentence);
            Assert.True(check.Ok == isRight, $"{sentence} {check.Complaint}");
        }
        Assert.DoesNotContain("Test Coach", picture.ToJson() + all.ToJson(), StringComparison.Ordinal);
    }

    /// <summary>Not a number, not a difference and not a name of it: neither in the picture nor in a look-up nor through what the app says itself.</summary>
    [Fact]
    public async Task Of_a_lap_that_is_not_his_to_pass_on_a_brain_learns_nothing()
    {
        var evening = Against(bought: true, allowed: false);
        var race = evening.Race;
        var picture = RacePicture.Whole(race, Rules);
        Assert.Equal(["against_target.is", "against_target.say"], picture.Facts.Where(fact => fact.Path.StartsWith("against_", StringComparison.Ordinal) || fact.Path.StartsWith("target_", StringComparison.Ordinal)).Select(fact => fact.Path));
        foreach (var corner in (int[])[0, 7, 30]) Assert.Equal(["not_for_you"], (await LookUp(race, corner)).Facts.Where(fact => fact.Path != "problem.say").Select(fact => fact.Text));
        // The app itself says all of it, and marks it.
        Assert.NotEmpty(evening.Coached);
        Assert.All(evening.Coached, heard => Assert.True(heard.Call.Facts.StaysHere && heard.Call.Facts.ToJson() == "{}"));
        var answer = evening.Answer("Where am I losing time?");
        Assert.Contains("in turn seven. The target carries more speed", answer.Text, StringComparison.Ordinal);
        Assert.True(answer.Call.Facts.StaysHere);
        // Said once more it still stays here.
        var isAsked = false;
        evening.Then = () => isAsked = isAsked || (evening.Line.State != LineState.Speaking && evening.Line.Heard[^1].Call.Name == "answer.losing-time" && evening.Director.Handle(new Heard(HeardKind.SayAgain), race));
        evening.Answer("Where am I losing time?");
        var answers = evening.Line.Heard.Where(heard => heard.Call.Name == "answer.losing-time").ToList();
        Assert.Equal(3, answers.Count);
        Assert.All(answers, heard => Assert.True(heard.Call.Facts.StaysHere));
        // He opens it, and from that moment on it is a lap like any other.
        evening.Settings.Race.Target.BoughtAllowed = true;
        Assert.False(RacePicture.For("answer.target", race, Rules).StaysHere);
        Assert.Contains("target_corner_1.where", (await LookUp(race, 0)).Facts.Select(fact => fact.Path));
    }

    /// <summary>What he lost in the dry is no answer on a wet road, and it is still nothing for a service.</summary>
    [Fact]
    public async Task On_a_wet_road_nobody_hears_what_was_lost_in_the_dry()
    {
        var evening = Against(bought: true, allowed: false);
        evening.Game = frame => frame.Weather.Wetness = 4;
        evening.Drive(Limit, 1);
        foreach (var question in (string[])["Where am I losing time?", "How does he take turn seven?", "Compare me with the target."]) Assert.Equal("On a wet track the target lap tells us nothing.", evening.Ask(question));
        foreach (var call in (string[])["answer.losing-time", "answer.target-corner", "answer.target", "target.corner"])
            Assert.Equal(["against_target.not_now"], RacePicture.For(call, evening.Race, Rules, new CallSubject(-1, new Place(PlaceKind.Turn, 7, "", float.NaN))).Facts.Where(fact => fact.Path.Contains("target", StringComparison.Ordinal)).Select(fact => fact.Path));
        Assert.Equal("wet", Text(await LookUp(evening.Race, 7), "problem.why"));
        // While the target says nothing he speaks of the driver's own passes again.
        evening.Settings.Engineer.TalkLevel = TalkLevel.Talkative;
        var before = evening.Coached.Count();
        evening.Drive(Limit, 4, spread: 0.1f).Drive(TargetStage.SlowerInside(Limit, 6, 4), 6, spread: 0.1f);
        Assert.All(evening.Coached.Skip(before), heard => Assert.Equal("coach", heard.Call.Name));
        Assert.NotEmpty(evening.Coached.Skip(before));
    }

    /// <summary>In a corner he often is as quick as on his best lap, or quicker. "The target" would be somebody else.</summary>
    [Fact]
    public void Where_he_is_quicker_than_on_his_own_best_lap_he_hears_it_so()
    {
        var evening = new Evening().Drive(TargetStage.SlowerInside(Limit, 6), 4, spread: 0);
        evening.Race.Target.Choose(evening.Race.Target.Own);
        evening.Drive(TargetStage.SlowerInside(Limit, 2), 4, spread: 0);
        Assert.Matches("^In turn seven you're [a-z ]+ quicker than on your best lap.$", evening.Ask("How do I take turn seven?"));
        Assert.Equal("On your best lap you used third gear, much like now.", evening.Ask("Am I losing time in turn nine?"));
    }

    private static string Text(FactSheet sheet, string path) => sheet.Facts.FirstOrDefault(fact => fact.Path == path).Text ?? "";

    private static float Value(FactSheet sheet, string path) => sheet.Facts.FirstOrDefault(fact => fact.Path == path).Value;

    // ---- who says it, and who gets to know it ----

    private static Call Closed(string text) => new("target.corner", new FactSheet(new Units(true, true), true).Block("target_corner").Add("lost", 0.4f, FactKind.Seconds, 1).KeepHere(), Room: 8, Free: true, Line: new Line("target.corner", 4, text, [], 4));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_stays_here_is_read_out_by_Windows_and_no_service_gets_to_know_it(bool announced)
    {
        const string secret = "Four tenths in turn seven. The target carries more speed.";
        // A line that speaks word for word would say everything: it is open, and is not used.
        var stage = new TalkStage(prepare: stage => stage.Voice.Exact = true);
        stage.Ask("How is my fuel?").UntilSilent();
        var call = Closed(secret);
        if (announced) stage.Radio.Prepare(call);
        stage.Run(3);
        stage.Radio.Say(call);
        stage.UntilSilent();
        Assert.Equal(secret, stage.Speaker.Said[^1]);
        Assert.Contains(secret, stage.Windows.Made);
        Assert.Contains(stage.Cards, card => card.Text.Contains("The target carries more speed", StringComparison.Ordinal));
        // His next question goes to a brain, with all that was said before.
        stage.Ask("What do you make of that?").UntilSilent();
        Assert.NotEmpty(stage.Quick.Requests);
        var told = string.Join('\n', stage.Quick.Requests.Concat(stage.Deep.Requests).SelectMany(request => request.History).Select(item => $"{item}").Concat(stage.Mouth.Made)
            .Concat(stage.Voice.Sessions.SelectMany(session => session.Told.Append(session.Request.ToString()))));
        Assert.DoesNotContain("turn seven", told, StringComparison.Ordinal);
        Assert.DoesNotContain("0.4", told, StringComparison.Ordinal);
        // It only learns that there was something.
        Assert.Contains("something about his target lap", told, StringComparison.Ordinal);
    }

    /// <summary>A brain that wants to compare gets no answer, but the driver does, from the app itself.</summary>
    [Theory]
    [InlineData(0, "losing-time")]
    [InlineData(7, "target-corner")]
    public void When_a_brain_asks_for_such_a_lap_the_app_answers_the_driver(int corner, string topic)
    {
        var stage = new TalkStage(prepare: stage =>
        {
            stage.LookUps.Add(Lookups.All[^1]);
            stage.Race.State.Target.Choose(new TargetLap(Coach.Length, Coach.Seconds.ToArray(), Coach.Throttle.ToArray(), Coach.Brake.ToArray(), Coach.Gear.ToArray()) { Bought = true });
        });
        const string secret = "Four tenths in turn seven.";
        stage.Direct = (heard, _) =>
        {
            if (heard.Topic != topic) return false;
            stage.Radio.Say(Closed(secret) with { Name = "answer." + topic, Line = new Line("answer." + topic, 1, secret, [], 3) });
            return true;
        };
        stage.Quick.Script.Enqueue([$"tool:compare_target {{\"corner\":{corner}}}"]);
        stage.Ask("What exactly does this guy do better than me there?").UntilSilent();
        Assert.Equal([secret], stage.Speaker.Said);
        Assert.Equal((topic, corner, true), (stage.Handled[^1].Topic, stage.Handled[^1].Corner, stage.Handled[^1].IsLast));
        var answer = Assert.Single(stage.Quick.Requests);
        Assert.DoesNotContain("turn seven", string.Join('\n', answer.History), StringComparison.Ordinal);
    }
}
