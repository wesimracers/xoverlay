using Wsr.Core.Demo;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Tests.FactTests;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests.GarageTests;

/// <summary>A race that was really driven and kept, and the talk about it afterwards.</summary>
public sealed class GarageRaceTests : WithFolder
{
    private readonly RaceMemory _memory;
    private readonly RaceSimulator _truth;
    private readonly RaceState _race;
    private readonly AppSettings _settings = new();
    private readonly StageLine _line = new();
    private readonly GarageDesk _desk;
    private readonly Director _director;
    private readonly Frame _frame = new();
    private readonly Counted _files;
    private bool _isOut, _keepsNothing;

    public GarageRaceTests()
    {
        _memory = new RaceMemory(_folder, RunAtOnce.Instance);
        _memory.Apply(_settings);
        _truth = new RaceSimulator(DemoScript.Busy with { Field = [(DemoScript.Gtp, 5), (DemoScript.Gt3, 9)], Player = 8, RaceSeconds = 1500, Seed = 7 });
        _race = new RaceState(_memory.Knowledge);
        var lab = new SetupLab(_memory.Knowledge, new CarLibrary(), RunAtOnce.Instance);
        _desk = new GarageDesk(lab, () => _settings, archive: _files = new Counted(_memory)) { Hears = true };
        _director = new Director(_line, new StageDesk(), () => _settings, _desk);
    }

    public override void Dispose()
    {
        _memory.Dispose();
        base.Dispose();
    }

    private void Run(double seconds, double step = 0.2) => _truth.RunUntil(_truth.Time + seconds, step, _frame, frame =>
    {
        frame.Player.Beside = SideBySide.Clear;
        if (_isOut) (frame.Player.Driving, frame.Player.InGarage) = (false, true);
        if (!_keepsNothing) _memory.Before(_race, frame, _truth.Info);
        _race.Update(frame, _truth.Info);
        if (!_keepsNothing) _memory.After(_race);
        _line.Step(_race.Now);
        _director.Watch(_race);
    });

    /// <summary>To the flag, and out of the car, as quickly as in the recorded races.</summary>
    private void Race()
    {
        for (var i = 0; i < 4000 && !(_race.Me >= 0 && _race.Laps[_race.Me].Finished); i++) Run(1);
        Assert.True(_race.Laps[_race.Me].Finished);
        Run(8);
        _isOut = true;
        _line.Heard.Clear();
    }

    private bool Tell(string words) => _director.Handle(Hearing.Understand(words, Language.English, []), _race);

    private string Heard => string.Join('\n', _line.Heard.Select(heard => heard.Text));
    private IEnumerable<string> Calls => _line.Heard.Select(heard => heard.Call.Name);

    // ---- the talk ----

    [Fact]
    public void In_the_garage_he_asks_how_it_was_and_then_tells_what_the_numbers_say()
    {
        Race();
        Run(40);
        Assert.Equal("How was it?", Heard);
        Assert.True(Tell("Good."));
        Run(60);
        Assert.Equal(["debrief.ask", "debrief.result", "race.bill", "debrief.next"], _line.Heard.Select(heard => heard.Call.Name));
        Assert.StartsWith("P two, two places gained since the start.", _line.Heard[1].Text, StringComparison.Ordinal);
        Assert.Contains("behind the winner.", _line.Heard[2].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void What_he_says_about_his_car_is_noted_and_is_an_answer_too()
    {
        Race();
        Run(40);
        Assert.True(Tell("The rear was loose on entry the whole race."));
        Run(60);
        Assert.Equal(["debrief.ask", "feel.noted", "debrief.result", "race.bill", "debrief.next"], Calls);
        Assert.Equal("Noted. Oversteer on the way in.", _line.Heard[1].Text);
    }

    /// <summary>He has answered, so he hears the numbers first. The question comes last, or he forgets it over them.</summary>
    [Fact]
    public void A_word_that_nobody_knows_is_asked_about_behind_the_numbers()
    {
        Race();
        Run(40);
        Assert.True(Tell("The car was sleepy all race."));
        Run(60);
        Assert.Equal(["debrief.ask", "debrief.result", "race.bill", "debrief.next", "word.ask"], Calls);
        Assert.True(Tell("No grip at all, front and rear."));
        Run(20);
        Assert.Equal("Got it. Sleepy means no grip, front and rear.", _line.Heard[^1].Text);
    }

    /// <summary>He has got out and tells of his car before anybody has asked. "How was it?" on top of the question about his word would be two at once.</summary>
    [Fact]
    public void How_it_was_he_asks_when_the_question_about_a_word_is_answered()
    {
        Race();
        Run(5);
        Assert.True(Tell("The car was sleepy."));
        Run(40);
        Assert.Equal(["word.ask"], Calls);
        Assert.True(Tell("The rear."));
        Run(40);
        Assert.Contains("debrief.ask", Calls);
    }

    /// <summary>He was asked how the race was, and not how the car is.</summary>
    [Theory]
    [InlineData("Brutal.")]
    [InlineData("It was gruesome.")]
    [InlineData("It was a slugfest.")]
    public void What_the_race_was_like_is_no_word_for_the_car(string said)
    {
        Race();
        Run(40);
        Assert.True(Tell(said));
        Run(60);
        Assert.Equal(["debrief.ask", "debrief.result", "race.bill", "debrief.next"], Calls);
    }

    [Theory]
    [InlineData("Not now.")]
    [InlineData("No.")]
    [InlineData("One moment.")]
    public void Whoever_does_not_want_to_talk_about_it_is_left_alone_until_he_asks(string said)
    {
        Race();
        Run(40);
        Assert.True(Tell(said));
        Run(300);
        Assert.Equal(["debrief.ask", "radio.copy"], Calls);
        Assert.True(Tell("How was my race?"));
        Run(20);
        Assert.Contains("debrief.result", Calls);
    }

    /// <summary>He looks for the entry of the race that is over. Whoever keeps no races has none, however long the app runs beside the results.</summary>
    [Fact]
    public void An_entry_that_never_comes_is_not_looked_for_all_evening()
    {
        _keepsNothing = true;
        Race();
        Run(1800);
        Assert.Empty(Calls);
        Assert.InRange(_files.Looks, 1, 12);
    }

    [Fact]
    public void Whoever_cannot_answer_hears_it_without_being_asked()
    {
        _desk.Hears = false;
        Race();
        Run(80);
        Assert.Equal(["debrief.result", "race.bill", "debrief.next"], _line.Heard.Select(heard => heard.Call.Name));
    }

    [Fact]
    public void His_own_question_is_answered_at_once_and_he_is_not_asked_any_more()
    {
        Race();
        Assert.True(Tell("How was my race?"));
        Run(60);
        Assert.DoesNotContain("debrief.ask", _line.Heard.Select(heard => heard.Call.Name));
        Assert.StartsWith("P two", Heard, StringComparison.Ordinal);
    }

    /// <summary>He is out of it, the others still drive: then the newest race on the shelf is one of another day.</summary>
    [Fact]
    public void In_the_middle_of_a_race_nobody_hears_about_the_one_before()
    {
        _memory.History.Add(new SessionRecord { Id = "261201-200000", At = DateTimeOffset.Now.AddDays(-20), Minutes = 60, Sim = Sim.IRacing, Kind = SessionKind.Race, Track = "Elsewhere", End = SessionEnd.Finished, ClassPlace = 3, CarsInClass = 12, Laps = 30 });
        Run(500);
        _isOut = true;
        _line.Heard.Clear();
        Assert.False(Tell("How was my race?"));
        Run(30);
        Assert.DoesNotContain("Elsewhere", Heard, StringComparison.Ordinal);
    }

    [Fact]
    public void Nobody_is_named_in_it_and_a_brain_gets_the_race_beside_the_picture_of_now()
    {
        Race();
        Run(40);
        var picture = _desk.Knows.Picture(_race, new PictureRules(new Units(true, true), Names: false, BoughtSetups: false)).ToJson();
        Assert.Contains("\"bill\":{\"behind_s\"", picture, StringComparison.Ordinal);
        Assert.DoesNotContain(_truth.Info.Drivers, driver => driver is not null && picture.Contains(driver.Name, StringComparison.Ordinal));
        var part = RaceStory.Part(_memory.NumbersOf(_memory.Newest(1)[0]), "rivals", 0, 5, new Units(true, true)).ToJson();
        Assert.Contains("usual_time", part, StringComparison.Ordinal);
        Assert.DoesNotContain(_truth.Info.Drivers, driver => driver is not null && part.Contains(driver.Name, StringComparison.Ordinal));
    }

    /// <summary>rFactor 2 has no names of models: a car is called like its team or its driver there.</summary>
    [Fact]
    public void A_car_that_has_the_name_of_a_team_is_told_to_a_brain_by_its_class()
    {
        var race = new SessionRecord { Id = "261224-203000", At = DateTimeOffset.Now, Sim = Sim.RFactor2, Kind = SessionKind.Race, Track = "Somewhere", Car = "Smith Family", Class = "GT3", End = SessionEnd.Finished, Laps = 12 };
        var story = RaceStory.Of(race, null, new Units(true, true)).ToJson();
        Assert.Contains("\"car\":\"GT3\"", story, StringComparison.Ordinal);
        Assert.DoesNotContain("Smith", story, StringComparison.Ordinal);
        Assert.Contains("Smith Family", RaceStory.Of(race with { Sim = Sim.IRacing }, null, new Units(true, true)).ToJson(), StringComparison.Ordinal);
    }

    // ---- the text beside the numbers ----

    private static readonly Chosen<IBrain> Nobody = new(null, "", "");

    private Task<string> Text(SummaryWriter writer, Chosen<IBrain> brain) => writer.TextAsync(_memory.Newest(1)[0], _memory.NumbersOf(_memory.Newest(1)[0])!, _settings, brain, CancellationToken.None);

    [Fact]
    public async Task Without_a_brain_the_summary_is_plain_and_useful_in_every_language()
    {
        Race();
        var writer = new SummaryWriter(_memory, RunAtOnce.Instance);
        foreach (var (language, good, next) in new[] { ("en", "What was good", "For next time"), ("pt-BR", "O que foi bom", "Pra próxima vez"), ("pt-PT", "O que foi bom", "Para a próxima vez"), ("es-ES", "Lo que salió bien", "Para la próxima vez"), ("es-419", "Lo que salió bien", "Para la próxima vez") })
        {
            _settings.Engineer.Language = language;
            var text = await Text(writer, Nobody);
            Assert.Contains(good, text, StringComparison.Ordinal);
            Assert.Contains(next, text, StringComparison.Ordinal);
            Assert.Contains("P4", text, StringComparison.Ordinal);
            Assert.InRange(text.Length, 300, 1200);
            Assert.DoesNotContain("{", text, StringComparison.Ordinal);
        }
    }

    /// <summary>The page about a race of twelve laps with these numbers, and what he would hear on the radio.</summary>
    private async Task<(string Page, FactSheet Heard)> Written(int points, string numbers, SessionEnd end = SessionEnd.Finished)
    {
        var race = new SessionRecord { Id = "261224-203000", At = DateTimeOffset.Now, Minutes = 50, Sim = Sim.IRacing, Kind = SessionKind.Race, Track = "Somewhere", Car = "Demo GT3", End = end, ClassPlace = end == SessionEnd.Finished ? 4 : 0, CarsInClass = 21, StartedFrom = 14, Laps = 12, Incidents = points };
        return (await new SummaryWriter(_memory, RunAtOnce.Instance).TextAsync(race, numbers, _settings, Nobody, CancellationToken.None), RaceStory.Of(race, numbers, new Units(true, true)));
    }

    [Fact]
    public async Task What_the_numbers_do_not_tell_is_not_claimed()
    {
        // Two free laps are no pattern, and a recording without the driver's hands says nothing about corners.
        const string pace = "\"pace\":{\"bestSeconds\":228.3,\"typicalSeconds\":228.9,\"spreadSeconds\":0.4},\"stints\":[{\"lapsThatCount\":2}]";
        var (page, _) = await Written(3, $"{{{pace}}}");
        Assert.Contains("Your best lap was 3:48.3.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("close together", page, StringComparison.Ordinal);
        Assert.DoesNotContain("corner", page, StringComparison.Ordinal);
        (page, _) = await Written(3, $"{{{pace.Replace("2}", "9}", StringComparison.Ordinal)},\"corners\":[{{\"fraction\":0.3,\"passes\":9,\"typicalLossSeconds\":0.02}}]}}");
        Assert.Contains("close together", page, StringComparison.Ordinal);
        Assert.Contains("No single corner costs you much.", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_place_without_a_name_stands_on_the_page_and_is_never_spoken()
    {
        const string trouble = "\"incidents\":[{\"lap\":2,\"fraction\":0.995,\"points\":1}],\"placesWithRepeatedTrouble\":[{\"fraction\":0.02,\"times\":3,\"sessions\":2,\"proven\":true}]";
        var (page, heard) = await Written(8, $"{{{trouble}}}");
        Assert.Contains("It has gone wrong 3 times at 2% of the lap by now.", page, StringComparison.Ordinal);
        Assert.Contains("Give yourself more room at 2% of the lap.", page, StringComparison.Ordinal);
        Assert.DoesNotContain(heard.Facts, fact => fact.Path.StartsWith("spot_1", StringComparison.Ordinal));
        // All of it in this one race: whether that was luck nobody knows, but more room there cannot hurt.
        (page, _) = await Written(8, $"{{{trouble.Replace("\"sessions\":2,\"proven\":true", "\"sessions\":1,\"proven\":false", StringComparison.Ordinal)}}}");
        Assert.Contains("It went wrong 3 times at 2% of the lap this evening.", page, StringComparison.Ordinal);
        Assert.Contains("Give yourself more room at 2% of the lap.", page, StringComparison.Ordinal);
        // It went wrong there on other evenings. This time it did not.
        (page, _) = await Written(8, $"{{{trouble.Replace("0.995", "0.5", StringComparison.Ordinal)}}}");
        Assert.DoesNotContain("at 2%", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(22, SessionEnd.Finished, "First without incident points, then quicker.", "")]
    [InlineData(0, SessionEnd.Finished, "Do it again like this.", "")]
    [InlineData(2, SessionEnd.Disqualified, "You were disqualified.", "again")]
    [InlineData(2, SessionEnd.Retired, "Your race was over after 12 laps.", "again")]
    [InlineData(2, SessionEnd.Left, "You left the race after 12 laps.", "again")]
    public async Task What_a_race_was_like_decides_what_is_said_about_the_next_one(int points, SessionEnd end, string said, string never)
    {
        var (page, _) = await Written(points, "{\"pace\":{\"bestSeconds\":91.2,\"typicalSeconds\":92.0}}", end);
        Assert.Contains(said, page, StringComparison.Ordinal);
        if (never.Length > 0) Assert.DoesNotContain(never, page, StringComparison.Ordinal);
        // Where nothing is known there is nothing to do again.
        Assert.DoesNotContain("again", (await Written(points, "{}", end)).Page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Of_what_a_brain_writes_only_that_stays_what_the_numbers_show()
    {
        Race();
        var brain = new Pen("""
            good: You went from {race.start_place} to {race.place}, a strong drive. Your best lap was a 1:32.0.
            time: Most of the {bill.behind_s} to the winner is {bill.most}. That was his fault.
            next: Look at your braking {corner_1.where}, there are {corner_1.lost_s} in it.
            """);
        var text = await Text(new SummaryWriter(_memory, RunAtOnce.Instance), new Chosen<IBrain>(brain, "deep", ""));
        Assert.Contains("a strong drive", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1:32.0", text, StringComparison.Ordinal);
        Assert.DoesNotContain("his fault", text, StringComparison.Ordinal);
        Assert.Contains("Look at your braking in turn 11", text, StringComparison.Ordinal);
        // What it has left out comes from the fixed sentences.
        Assert.Contains("What went wrong", text, StringComparison.Ordinal);
        Assert.Contains("Incidents: 5 points in 15 laps.", text, StringComparison.Ordinal);
        Assert.DoesNotContain(_truth.Info.Drivers, driver => driver is not null && brain.Got.Contains(driver.Name, StringComparison.Ordinal));
    }

    /// <summary>The line is there, but nobody answers. He has written half a sentence at most.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("good: A strong drive from start to finish. And then there was the")]
    public async Task When_the_service_hangs_the_page_is_written_all_the_same(string half)
    {
        Race();
        var clock = new FakeTime();
        var writer = new SummaryWriter(_memory, RunAtOnce.Instance, clock: clock);
        var text = writer.TextAsync(_memory.Newest(1)[0], _memory.NumbersOf(_memory.Newest(1)[0])!, _settings, new Chosen<IBrain>(new Silent(half), "deep", ""), CancellationToken.None);
        await Task.Delay(100);
        Assert.False(text.IsCompleted);
        clock.Advance(121);
        var page = await text.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Contains("For next time", page, StringComparison.Ordinal);
        Assert.Equal(half.Length > 0, page.Contains("A strong drive from start to finish.", StringComparison.Ordinal));
        Assert.DoesNotContain("there was the", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_summary_is_written_when_he_stands_and_never_while_he_drives_and_goes_with_its_session()
    {
        Race();
        var writer = new SummaryWriter(_memory, RunAtOnce.Instance);
        // The others are still coming home: gaps and places are not certain yet.
        writer.Look(_settings, Nobody, drives: false);
        Assert.False(_memory.HasSummary(_memory.Newest(1)[0]));
        Run(200);
        writer = new SummaryWriter(_memory, RunAtOnce.Instance);
        writer.Look(_settings, Nobody, drives: true);
        Assert.False(_memory.HasSummary(_memory.Newest(1)[0]));
        writer.Look(_settings, Nobody, drives: false);
        var session = _memory.Newest(1)[0];
        Assert.True(SpinWait.SpinUntil(() => _memory.HasSummary(session), 5000));
        var folder = Path.GetDirectoryName(Path.Combine(_folder, "summaries", session.Numbers[0]))!;
        Assert.Equal([".json", ".txt"], Directory.EnumerateFiles(folder).Select(Path.GetExtension).Order());
        Assert.Contains("Demo Park", ((Wsr.Core.Ui.Pages.IPastRaces)_memory).SummaryOf(session), StringComparison.Ordinal);
        _memory.Erase(session);
        Assert.Empty(Directory.EnumerateFiles(folder));
        Assert.Equal("", _memory.SummaryOf(session));
    }

    // ---- the words in the small file of a race ----

    private const string Form = """
        Here it is: {"summary": "Fourth from sixth. Clean first laps gave two places.\nTurn 11 cost two tenths a lap.", "next_time": ["Brake later into turn 11", " Save nothing."], "setup": "Calm, a little slow on exit.", "weather": ""}
        """;

    private RaceText? WordsOf(Chosen<IBrain> brain)
    {
        var writer = new SummaryWriter(_memory, RunAtOnce.Instance);
        writer.Look(_settings, brain, drives: false);
        var session = _memory.Newest(1)[0];
        Assert.True(SpinWait.SpinUntil(() => _memory.HasSummary(session) && _memory.HasRaceText(session), 5000));
        return RaceSummary.TextIn(System.Text.Encoding.UTF8.GetBytes(_memory.RaceOf(session)!));
    }

    /// <summary>His wish: the AI writes at most 200 words about every race, for the next time here.</summary>
    [Fact]
    public void A_brain_writes_the_words_of_a_race_and_they_stand_on_its_page()
    {
        Race();
        Run(200);
        var brain = new Pen(Form);
        var words = WordsOf(new Chosen<IBrain>(brain, "deep", ""))!;
        Assert.Equal("Fourth from sixth. Clean first laps gave two places. Turn 11 cost two tenths a lap.", words.Summary);
        Assert.Equal(["Brake later into turn 11", "Save nothing."], words.NextTime);
        Assert.Equal(("Calm, a little slow on exit.", ""), (words.Setup, words.Weather));
        // It gets the race turn by turn and all laps, and nobody by name.
        Assert.Contains("incidents_by_turn", brain.Got, StringComparison.Ordinal);
        Assert.Contains("fuelUsedLitres", brain.Got, StringComparison.Ordinal);
        Assert.DoesNotContain(_truth.Info.Drivers, driver => driver is not null && brain.Got.Contains(driver.Name, StringComparison.Ordinal));
        var page = _memory.SummaryOf(_memory.Newest(1)[0])!;
        Assert.Contains("What it came down to\nFourth from sixth.", page, StringComparison.Ordinal);
        Assert.Contains("For next time\nBrake later into turn 11. Save nothing.\nSetup\n", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Weather", page, StringComparison.Ordinal);
        // Once is enough.
        brain.Got = "";
        new SummaryWriter(_memory, RunAtOnce.Instance).Look(_settings, new Chosen<IBrain>(brain, "deep", ""), drives: false);
        Thread.Sleep(100);
        Assert.Equal("", brain.Got);
    }

    [Theory]
    [InlineData("I am sorry, I cannot do that.")]
    [InlineData("{\"summary\": \"\", \"next_time\": []}")]
    [InlineData("{\"summary\": \"It was")]
    public void What_a_brain_does_not_write_comes_from_the_numbers(string reply)
    {
        Race();
        Run(200);
        var words = WordsOf(new Chosen<IBrain>(new Pen(reply), "deep", ""))!;
        Assert.Contains("points", words.Summary, StringComparison.Ordinal);
        Assert.NotEmpty(words.NextTime);
        Assert.InRange(words.Summary.Split(' ').Length, 10, RaceText.MostWords);
    }

    /// <summary>Before the next race on the track he can look up what he has written after the earlier ones.</summary>
    [Fact]
    public void What_was_written_about_earlier_races_here_he_can_look_up()
    {
        Race();
        Run(200);
        WordsOf(new Chosen<IBrain>(new Pen(Form), "deep", ""));
        var file = _memory.RaceOf(_memory.Newest(1)[0])!;
        var notes = PastRaceTalk.NotesFrom([file, "{ half a file"], new PictureRules(new Units(true, true), Names: true, BoughtSetups: false)).ToJson();
        Assert.Contains("Turn 11 cost two tenths a lap.", notes, StringComparison.Ordinal);
        Assert.Contains("\"for_next_time\":\"Brake later into turn 11 Save nothing.\"", notes, StringComparison.Ordinal);
        Assert.Contains("Calm, a little slow on exit.", notes, StringComparison.Ordinal);
        Assert.Contains(" points\"", notes, StringComparison.Ordinal);
        Assert.DoesNotContain("weather", notes, StringComparison.Ordinal);
        Assert.Contains("no race here so far", PastRaceTalk.NotesFrom([], new PictureRules(new Units(true, true), Names: true, BoughtSetups: false)).ToJson(), StringComparison.Ordinal);
        // The race that is on is no earlier one.
        var call = new ToolCall("1", "get_past_race", """{"race":"","about":"notes_from_here"}""");
        Assert.Contains("no race here so far", PastRaceTalk.Find(_memory, call, new PictureRules(new Units(true, true), Names: true, BoughtSetups: false), _truth.Info).ToJson(), StringComparison.Ordinal);
        // On the next evening here it goes along with every question, from the first one on.
        _race.GoSilent();
        var next = new RaceSimulator(DemoScript.Dry);
        var state = new RaceState(_memory.Knowledge);
        var desk = new GarageDesk(new SetupLab(_memory.Knowledge, new CarLibrary(), RunAtOnce.Instance), () => _settings, archive: _memory);
        next.RunUntil(30, 1, new Frame(), frame => state.Update(frame, next.Info));
        Assert.True(SpinWait.SpinUntil(() =>
        {
            next.RunUntil(next.Time + 1, 1, new Frame(), frame => state.Update(frame, next.Info));
            return Background().Contains("last_race_here", StringComparison.Ordinal);
        }, 5000));
        Assert.Contains("Turn 11 cost two tenths a lap.", Background(), StringComparison.Ordinal);

        string Background() => desk.Knows.Background(state, new PictureRules(new Units(true, true), Names: false, BoughtSetups: false))!.ToJson();
    }

    /// <summary>The app runs all day beside the clock.</summary>
    [Fact]
    public void Where_there_is_nothing_to_write_no_file_is_read_until_something_is_new()
    {
        Race();
        Run(200);
        var files = new Counted(_memory);
        var writer = new SummaryWriter(files, RunAtOnce.Instance);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            writer.Look(_settings, Nobody, drives: false);
            return _memory.HasSummary(_memory.Newest(1)[0]);
        }, 5000));
        Thread.Sleep(50);
        writer.Look(_settings, Nobody, drives: false);
        var looks = files.Looks;
        for (var i = 0; i < 100; i++) writer.Look(_settings, Nobody, drives: false);
        Assert.Equal(looks, files.Looks);
        Run(400);                       // the entry of the race is brought up to date now and then
        writer.Look(_settings, Nobody, drives: false);
        Assert.Equal(looks + 1, files.Looks);
    }

    private sealed class Counted(IRaceArchive files) : IRaceArchive
    {
        public int Looks { get; private set; }
        public int Version => files.Version;

        public IReadOnlyList<SessionRecord> Newest(int count)
        {
            Looks++;
            return files.Newest(count);
        }

        public bool IsSettled(SessionRecord session) => files.IsSettled(session);
        public string? NumbersOf(SessionRecord session) => files.NumbersOf(session);
        public string? RecordingOf(SessionRecord session) => files.RecordingOf(session);
        public bool HasSummary(SessionRecord session) => files.HasSummary(session);
        public void KeepSummary(SessionRecord session, string text) => files.KeepSummary(session, text);
        public string? RaceOf(SessionRecord session) => files.RaceOf(session);
        public bool HasRaceText(SessionRecord session) => files.HasRaceText(session);
        public void KeepRaceText(SessionRecord session, RaceText text) => files.KeepRaceText(session, text);
        public IReadOnlyList<string> EarlierRaces(Sim sim, string trackKey, string carPath, int most) => files.EarlierRaces(sim, trackKey, carPath, most);
    }

    [Fact]
    public void With_the_switch_off_nothing_is_written()
    {
        _settings.SetupLab.Summaries = false;
        Race();
        Run(200);
        new SummaryWriter(_memory, RunAtOnce.Instance).Look(_settings, Nobody, drives: false);
        Assert.False(_memory.HasSummary(_memory.Newest(1)[0]));
    }

    // ---- questions on another day ----

    private RadioSetup Reader(IBrain brain, bool names = false) => new(new EngineerParts(new(null, "", ""), new(brain, "deep", ""), new(null, "", ""), new(null, "", ""), new(null, "", ""), ""), new Mute(), _settings.Engineer, new PictureRules(new Units(true, true), names, BoughtSetups: false));

    [Fact]
    public async Task On_another_day_any_lap_and_any_rival_of_a_race_can_be_asked_about()
    {
        Race();
        Run(200);
        var session = _memory.Newest(1)[0];
        Assert.NotNull(_memory.RecordingOf(session));
        using var talk = new PastRaceTalk(_memory);
        var brain = new Planned(["""tool:list_laps {"car":"me","count":20}""", """tool:get_past_race {"race":"the_last_one","about":"rivals","from_lap":0,"count":5}""", "Your best lap was {me_laps.best_lap_time}. Lap nine took {me_laps.lap_9_time}. Lap eight was a 3:31.7."]);
        var answer = await talk.AskAsync(session, "What was my best lap?", Reader(brain));
        // As something to read: numbers in digits. The wrong lap time is put right.
        Assert.Matches("^Your best lap was 1:[0-9]{2}\\.[0-9]\\. Lap 9 took 1:[0-9]{2}\\.[0-9]\\. Lap 8 was a 1:[0-9]{2}\\.[0-9]\\.$", answer);
        Assert.Contains("\"rival\":{\"columns\"", brain.LastRequest, StringComparison.Ordinal);
        Assert.Contains("is over", brain.LastRequest, StringComparison.Ordinal);
        // No recording knows against which lap he drove then. "You have no target lap" would be wrong.
        Assert.Contains("list_laps", brain.Tools);
        Assert.DoesNotContain("compare_target", brain.Tools);
        Assert.DoesNotContain(_truth.Info.Drivers, driver => driver is not null && brain.LastRequest.Contains(driver.Name, StringComparison.Ordinal));
        // The next question goes on with the same talk, and the race is not read again.
        File.Delete(_memory.RecordingOf(session)!);
        Assert.Matches("1:[0-9]{2}", await talk.AskAsync(session, "And again?", Reader(new Planned(["""tool:list_laps {"car":"me","count":3}""", "It was {me_laps.best_lap_time}."]))));
    }

    [Fact]
    public async Task Names_that_he_does_not_want_to_send_any_more_do_not_go_along_with_the_next_question()
    {
        Race();
        Run(200);
        var session = _memory.Newest(1)[0];
        using var talk = new PastRaceTalk(_memory);
        string[] rounds = ["""tool:get_field {"class":"","from_place":1,"count":12}""", "Lap nine took {me_laps.lap_9_time}.", "That's all I can see."];
        var brain = new Planned(rounds);
        await talk.AskAsync(session, "Who won?", Reader(brain, names: true));
        Assert.Contains(_truth.Info.Drivers, driver => driver is not null && brain.LastRequest.Contains(driver.Name, StringComparison.Ordinal));
        brain = new Planned(rounds);
        await talk.AskAsync(session, "And who was second?", Reader(brain));
        Assert.DoesNotContain(_truth.Info.Drivers, driver => driver is not null && brain.LastRequest.Contains(driver.Name, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_a_recording_the_numbers_have_to_do_and_what_they_do_not_know_he_does_not_say()
    {
        Race();
        Run(200);
        var session = _memory.Newest(1)[0];
        File.Delete(_memory.RecordingOf(session)!);
        using var talk = new PastRaceTalk(_memory);
        var brain = new Planned(["""tool:get_past_race {"race":"","about":"laps","from_lap":3,"count":2}""", "Lap three took {lap_3.time}. Lap four was a 2:31.7, so that one hurt."]);
        var answer = await talk.AskAsync(session, "How was lap three?", Reader(brain));
        Assert.Matches("^Lap 3 took 1:[0-9]{2}\\.[0-9]\\.$", answer);
        Assert.Contains("there is none any more", brain.LastRequest, StringComparison.Ordinal);
        // Nothing at all to say: then he says that.
        Assert.Contains((await talk.AskAsync(session, "Who was at fault?", Reader(new Planned(["Number 38 hit you on purpose.", "It was his fault."])))).TrimEnd('.'), new[] { "I don't know that", "I can't tell you that" });
    }

    [Fact]
    public async Task When_he_begins_to_drive_a_question_about_an_old_race_ends()
    {
        Race();
        Run(200);
        using var talk = new PastRaceTalk(_memory);
        var asked = talk.AskAsync(_memory.Newest(1)[0], "How was it?", Reader(new Silent()));
        await Task.Delay(300);
        Assert.False(asked.IsCompleted);
        talk.Tidy(drives: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asked);
    }

    /// <summary>Its service never answers, or not to the end.</summary>
    private sealed class Silent(string half = "") : IBrain
    {
        public string Provider => "silent";
        public IReadOnlyList<string> Recommended(bool quick) => [];
        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => Task.FromResult<IReadOnlyList<string>>([]);
        public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => default;

        public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken stop)
        {
            if (half.Length > 0) yield return new BrainText(half);
            await Task.Delay(Timeout.Infinite, stop);
        }
    }

    /// <summary>A brain that always writes the same, and remembers what it was given.</summary>
    private sealed class Pen(string text) : IBrain
    {
        public string Got { get; set; } = "";
        public string Provider => "test";
        public IReadOnlyList<string> Recommended(bool quick) => [];
        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => Task.FromResult<IReadOnlyList<string>>([]);
        public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => default;

        public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken stop)
        {
            Got = request.Rules + string.Concat(request.History.OfType<RaceFacts>().Select(facts => facts.Json));
            await Task.Yield();
            yield return new BrainText(text);
            yield return new BrainDone(StopReason.Finished, new BrainTurn("", "", text, [], default));
        }
    }
}
