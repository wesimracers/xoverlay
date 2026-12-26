using System.Text;
using System.Text.Json;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class MemoryHistoryTests : WithFolder
{
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 5)], Player = 4, Formation = 3 };

    /// <summary>All files but those of what was learned about tracks and cars: a session that is erased leaves them.</summary>
    private string[] FilesOfSessions() => [.. Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories).Where(file => !file.StartsWith(Path.Combine(_folder, "knowledge"), StringComparison.Ordinal))];

    [Fact]
    public void After_a_session_there_is_an_entry_with_result_conditions_and_people()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(130);
        evening.Race.End();
        var entry = Assert.Single(evening.Memory.History.All);
        Assert.Equal(("Demo Park Full", "demo-park", "Demo GT3", "GT3", SessionKind.Race), (entry.Track, entry.TrackKey, entry.Car, entry.Class, entry.Kind));
        Assert.Equal((evening.Frame.PlayerCar.ClassPosition, evening.Frame.PlayerCar.Position, 5, 1), (entry.ClassPlace, entry.Place, entry.CarsInClass, entry.Laps));
        Assert.Equal((24f, 30f, 1, 1, false), (entry.AirTemp, entry.HottestTrack, entry.Driest, entry.Wettest, entry.Rain));
        Assert.InRange(entry.Minutes, 2.0, 2.2);
        Assert.Empty(entry.People);                 // the list does not carry them around
        var whole = Opened(evening.Memory, entry.Id);
        Assert.Equal(7, whole.People.Count);
        Assert.Equal("GT3", whole.People[0].Class); // the own class first
        Assert.DoesNotContain(whole.People, person => person.Name == evening.Simulator.Info.Driver(4)!.Name);
        Assert.True(File.Exists(Path.Combine(evening.Memory.Recordings, Assert.Single(whole.Recordings))));
    }

    [Fact]
    public void Somebody_who_hardly_drove_gets_no_entry()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(50);
        evening.Race.End();
        Assert.Empty(evening.Memory.History.All);
        Assert.Empty(RecordingFolder.All(evening.Memory.Recordings));
    }

    /// <summary>Practice, qualifying, race: only the frame of the next session tells that one is over.</summary>
    [Fact]
    public void When_the_next_session_begins_the_last_one_has_its_entry_and_its_recording()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(130);
        evening.Next(Small with { Seed = 99 });
        evening.Run(30);
        var entry = Assert.Single(evening.Memory.History.All);
        using (var replay = new ReplayReader(Path.Combine(evening.Memory.Recordings, Assert.Single(entry.Recordings)))) Assert.InRange(replay.EndSessionTime, 129.9, 130.1);
        evening.Race.End();
        Assert.Single(evening.Memory.History.All);      // half a minute of the second one is not worth an entry
        Assert.Equal(entry.Recordings, RecordingFolder.All(evening.Memory.Recordings).Select(file => file.Name));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void A_practice_without_a_lap_leaves_an_entry_and_a_recording_only_when_the_driver_asked_for_it(bool asked, int entries)
    {
        using var evening = new Evening(_folder, Small);
        var practice = evening.Simulator.Info with { Sessions = [new SessionItem(0, SessionKind.Practice, "PRACTICE", 3600, -1)] };
        evening.Run(20, practice);
        if (asked) evening.Memory.Record(on: true);
        evening.Run(100, practice);
        evening.Race.End();
        Assert.Equal(entries, evening.Memory.History.All.Count);
        Assert.Equal(evening.Memory.History.All.SelectMany(entry => entry.Recordings), RecordingFolder.All(evening.Memory.Recordings).Select(file => file.Name));
    }

    [Fact]
    public void Who_does_not_want_his_races_kept_finds_nothing_of_them()
    {
        using var evening = new Evening(_folder, Small);
        evening.Memory.Apply(new AppSettings { Recording = new RecordingSettings { On = false } });
        evening.Run(320);
        evening.Memory.Knowledge.Save(new("pace", Sim.IRacing), new Learned([1], []), LearnedJson.Default.Learned);
        evening.Race.End();
        Assert.Empty(evening.Memory.History.All);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
        evening.Memory.Apply(new AppSettings());        // from the next lap on he does
        evening.Run(420);
        evening.Race.End();
        Assert.Single(evening.Memory.History.All);
    }

    [Fact]
    public void A_moment_marked_in_the_first_minute_is_not_thrown_away()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(20);
        evening.Race.Events.Add(RaceEventKind.DriverMark, evening.Race.Me);
        evening.Run(40);
        evening.Race.End();
        var entry = Assert.Single(evening.Memory.History.All);
        Assert.Single(entry.Marks);
        Assert.EndsWith("_marked.wsr", Assert.Single(entry.Recordings), StringComparison.Ordinal);
        Assert.Equal(2, RecordingFolder.All(evening.Memory.Recordings).Count());
    }

    [Fact]
    public void After_a_power_cut_the_race_is_in_the_list_all_the_same()
    {
        using var evening = new Evening(_folder, Small);
        IPastRaces page = evening.Memory;
        evening.Run(290);
        Assert.Empty(evening.Memory.History.All);
        evening.Run(310);
        Assert.Empty(page.Sessions);                // the page shows the running session anyway, as "now"
        Assert.NotNull(page.Running);
        var after = new HistoryStore(Path.Combine(_folder, "history"), RunAtOnce.Instance);     // the PC went off, this is the next day
        Assert.Equal((2, 1), (Assert.Single(after.All).Laps, after.All[0].Recordings.Count));
    }

    [Fact]
    public void A_recording_that_was_stopped_and_started_again_is_one_session_with_two_files()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(100);
        evening.Race.Events.Add(RaceEventKind.DriverMark, evening.Race.Me);
        evening.Run(101);
        evening.Memory.Record(false);
        evening.Run(110);
        evening.Memory.Record(true);
        evening.Run(130);
        evening.Race.End();
        var entry = evening.Memory.History.All[0];
        Assert.Equal(2, entry.Recordings.Count);
        Assert.Equal(entry.Recordings.Append(entry.Marks[0].Clip).Order(), RecordingFolder.All(evening.Memory.Recordings).Select(file => file.Name).Order());
        using var first = new ReplayReader(Path.Combine(evening.Memory.Recordings, entry.Recordings[0]));
        Assert.InRange(first.EndSessionTime, 100, 106);         // the second part has not taken its place
    }

    [Theory]
    [InlineData(CarOutcome.Finished, SessionEnd.Finished)]
    [InlineData(CarOutcome.Retired, SessionEnd.Retired)]
    [InlineData(CarOutcome.Disqualified, SessionEnd.Disqualified)]
    [InlineData(CarOutcome.Unknown, SessionEnd.Left)]
    public void The_entry_says_how_the_race_ended(CarOutcome outcome, SessionEnd end)
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(130);
        evening.Frame.PlayerCar.Outcome = outcome;
        evening.Take(evening.Frame.Clock + 2);
        evening.Race.End();
        Assert.Equal(end, evening.Memory.History.All[0].End);
    }

    /// <summary>iRacing never says of a car that it has finished, only that it runs or is gone.</summary>
    [Fact]
    public void Who_lost_the_connection_came_back_and_finished_has_finished()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(130);
        foreach (var outcome in (CarOutcome[])[CarOutcome.Retired, CarOutcome.Running])
        {
            evening.Frame.PlayerCar.Outcome = outcome;
            evening.Take(evening.Frame.Clock + 2);
        }
        evening.Race.Keep();
        Assert.Equal(SessionEnd.Left, evening.Memory.History.All[0].End);
        evening.Race.Laps[4].Finished = true;
        evening.Race.End();
        Assert.Equal(SessionEnd.Finished, evening.Memory.History.All[0].End);
    }

    [Fact]
    public void Who_joined_late_is_not_told_that_he_started_where_he_was_then()
    {
        using var evening = new Evening(_folder, Small);
        evening.Simulator.RunUntil(200, 0.5, evening.Frame, _ => { });
        evening.Run(330);
        evening.Race.End();
        Assert.Equal((0, -1), (evening.Memory.History.All[0].StartedFrom, evening.Memory.History.All[0].Stops));
    }

    /// <summary>Without a qualifying iRacing tells the places of the grid only a minute after the green flag. The page after the race says the same as the table.</summary>
    [Fact]
    public void Where_he_has_started_is_known_as_soon_as_the_game_has_said_it()
    {
        using var evening = new Evening(_folder, Small);
        var place = 0;
        evening.Simulator.RunUntil(130, 0.25, evening.Frame, _ =>
        {
            place = place == 0 ? evening.Frame.PlayerCar.ClassPosition : place;
            if (evening.Frame.SessionTime < 60) foreach (ref var car in evening.Frame.Cars.AsSpan()) (car.Position, car.ClassPosition) = (0, 0);
            evening.Take(evening.Frame.Clock, evening.Simulator.Info with { QualifyingClassPosition = new Dictionary<int, int>() });
        });
        evening.Race.End();
        Assert.True(evening.Race.Standings.TryRow(Small.Player, out var row));
        Assert.Equal((evening.Memory.History.All[0].StartedFrom, true), (row.ClassPosition + row.PlacesGained!.Value, place > 0));
    }

    [Fact]
    public void Who_took_the_place_of_somebody_who_left_does_not_give_him_his_result()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(60);
        var drivers = evening.Simulator.Info.Drivers.ToArray();
        var gone = drivers[2]!;
        drivers[2] = gone with { EntryId = 77, Name = "Somebody new", DriverId = 5555, CarNumber = "777" };
        evening.Run(130, evening.Simulator.Info with { Version = 2, Drivers = drivers });
        evening.Race.End();
        var people = Opened(evening.Memory, evening.Memory.History.All[0].Id).People;
        Assert.Equal((evening.Frame.Cars[2].ClassPosition, 0), (people.Single(person => person.Number == "777").Place, people.Single(person => person.Number == gone.CarNumber).Place));
    }

    [Fact]
    public void Nobody_of_the_first_race_is_shown_in_the_second_one()
    {
        using var evening = new Evening(_folder, Small);
        IPastRaces page = evening.Memory;
        evening.Run(130);
        evening.Next(Small with { Seed = 99, Formation = 60 });
        var facts = evening.Simulator.Info with { Drivers = [.. evening.Simulator.Info.Drivers.Select(driver => driver! with { Name = driver.Name + " junior", DriverId = driver.DriverId + 5000 })] };
        foreach (var moment in (double[])[40, 70])      // on the formation lap and after the green flag
        {
            evening.Run(moment, facts);
            Assert.Equal(7, page.Running!.People.Count);
            Assert.All(page.Running.People, person => Assert.EndsWith("junior", person.Name, StringComparison.Ordinal));
        }
        evening.Next(Small with { Seed = 199, Formation = 60 });
        evening.Run(130);                               // its green flag falls at the same second of the session clock
        Assert.Equal(7, page.Running!.People.Count);
    }

    [Fact]
    public void The_entry_is_there_as_soon_as_the_game_has_closed_and_stays_the_only_one()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(130);
        evening.Race.GoSilent();
        evening.Race.Keep();
        Assert.Equal(1, Assert.Single(evening.Memory.History.All).Laps);
        evening.Run(230);                           // the game came back into the same race
        evening.Race.End();
        Assert.Equal(2, Assert.Single(evening.Memory.History.All).Laps);
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "history")));
    }

    [Fact]
    public void A_restart_of_the_app_in_the_same_race_makes_one_entry_of_two()
    {
        var facts = new RaceSimulator(Small).Info with { EventKey = "iracing-1234-0" };
        using (var first = new Evening(_folder, Small))
        {
            first.Run(130, facts);
            first.Race.Events.Add(RaceEventKind.DriverMark, first.Race.Me);
            first.Run(131, facts);
            first.Race.End();
        }
        // Here both runs begin in the same second and would get the same name.
        var written = Assert.Single(Directory.GetFiles(Path.Combine(_folder, "history")));
        File.WriteAllText(Path.Combine(_folder, "history", "261201-100000.json"), File.ReadAllText(written).Replace($"\"Id\": \"{Path.GetFileNameWithoutExtension(written)}\"", "\"Id\": \"261201-100000\"", StringComparison.Ordinal));
        File.Delete(written);
        using var second = new Evening(_folder, Small);
        second.Simulator.RunUntil(140, 0.5, second.Frame, _ => { });
        second.Run(450, facts);                     // long enough for an entry in between
        second.Race.Events.Add(RaceEventKind.DriverMark, second.Race.Me);
        second.Run(451, facts);
        second.Race.End();
        var entry = Assert.Single(second.Memory.History.All);
        Assert.Equal((4, 2), (entry.Laps, entry.Marks.Count));
        Assert.Equal(2, entry.Recordings.Count);
        Assert.All(entry.Recordings, name => Assert.True(File.Exists(Path.Combine(second.Memory.Recordings, name)), name));
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "history")));
    }

    [Fact]
    public void What_both_parts_of_an_interrupted_race_saw_is_put_together()
    {
        var earlier = new SessionRecord { Id = "261224-200000", StartedFrom = 5, Driest = 3, Wettest = 6, CoolestTrack = 18, HottestTrack = 22, Rain = true, End = SessionEnd.Finished };
        var later = new SessionRecord { Id = "261224-210000", StartedFrom = 2, Laps = 40, Driest = 1, Wettest = 2, HottestTrack = 25 };
        var whole = later.After(earlier);
        Assert.Equal(("261224-200000", 5, 40, SessionEnd.Finished), (whole.Id, whole.StartedFrom, whole.Laps, whole.End));
        Assert.Equal((1, 6, 18f, 25f, true), (whole.Driest, whole.Wettest, whole.CoolestTrack, whole.HottestTrack, whole.Rain));
        Assert.Equal((3, 6), (new SessionRecord().After(earlier).Driest, new SessionRecord().After(earlier).Wettest));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_was_erased_after_the_game_had_closed_does_not_come_back_with_the_end_of_the_app(bool all)
    {
        using var evening = new Evening(_folder, Small);
        IPastRaces page = evening.Memory;
        evening.Run(130);
        evening.Race.GoSilent();
        evening.Race.Keep();
        if (all) page.EraseAll();
        else page.Erase(Assert.Single(page.Sessions));
        evening.Race.End();
        Assert.Empty(page.Sessions);
        Assert.Empty(FilesOfSessions());
        evening.Run(260);                           // he goes back into the race after all: the rest of it counts
        evening.Race.End();
        var entry = Assert.Single(evening.Memory.History.All);
        using var replay = new ReplayReader(Path.Combine(evening.Memory.Recordings, Assert.Single(entry.Recordings)));
        Assert.InRange(replay.NextSessionTime, 130, 130.5);
        Assert.Equal((Games.ReadResult.Fresh, "demo-park"), (replay.Read(evening.Frame), replay.Info.Track.Key));
    }

    [Fact]
    public void What_was_erased_during_a_race_does_not_come_back_with_its_end()
    {
        var history = new HistoryStore(_folder, RunAtOnce.Instance);
        history.Add(new SessionRecord { Id = "261224-200000", EventKey = "iracing-1234-2", People = [new(7, "Eva Silva", "", "7", "GT3", 1, [])] });
        var later = new SessionRecord { Id = "261224-210000", EventKey = "iracing-1234-2" };
        history.Add(later);
        Assert.Equal(["261224-200000"], history.All.Select(entry => entry.Id));     // one session, restarted
        history.EraseAll();
        history.Add(later);
        Assert.Equal(["261224-210000"], history.All.Select(entry => entry.Id));
        Assert.DoesNotContain("Silva", string.Concat(Directory.GetFiles(_folder).Select(File.ReadAllText)), StringComparison.Ordinal);
    }

    [Fact]
    public void Who_was_near_when_points_were_given_stands_first()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(100);
        var near = evening.Race.Relative.Behind[0].Interval > -1.5f ? evening.Race.Relative.Behind[0].Car : evening.Race.Relative.Ahead[0].Car;
        var far = evening.Race.Relative.Ahead[^1].Car;
        evening.Race.Events.Add(RaceEventKind.IncidentPoints, evening.Race.Me, far, value: 4);      // the game names a car that is gone again
        var lap = evening.Frame.PlayerCar.Lap;
        evening.Run(130);
        evening.Race.End();
        var people = Opened(evening.Memory, evening.Memory.History.All[0].Id).People;
        Assert.Equal([lap], people[0].NearAt);
        foreach (var car in new[] { near, far }) Assert.Contains(people.TakeWhile(person => person.NearAt.Count > 0), person => person.Number == evening.Simulator.Info.Driver(car)!.CarNumber);
    }

    [Fact]
    public void A_mark_keeps_the_last_half_minute_whether_or_not_the_race_is_recorded()
    {
        using var evening = new Evening(_folder, Small);
        evening.Memory.Apply(new AppSettings { Recording = new RecordingSettings { On = false } });
        evening.Run(100);
        evening.Race.Events.Add(RaceEventKind.PositionLost, evening.Race.Me);
        evening.Race.Events.Add(RaceEventKind.DriverMark, evening.Race.Me);
        evening.Run(130);
        evening.Race.End();
        var mark = Assert.Single(evening.Memory.History.All[0].Marks);
        Assert.Contains("PositionLost", mark.Before);
        Assert.InRange(mark.SessionTime, 99.9, 100.3);
        using var clip = new ReplayReader(Path.Combine(evening.Memory.Recordings, mark.Clip));
        Assert.InRange(clip.EndSessionTime - clip.NextSessionTime, 30, 36);
        Assert.InRange(clip.EndSessionTime, 99.9, 100.3);
    }

    [Fact]
    public void A_recording_with_a_marked_moment_is_kept_longer()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(100);
        evening.Race.Events.Add(RaceEventKind.DriverMark, evening.Race.Me);
        evening.Run(101);                           // Windows may end the app any time after that
        var entry = Assert.Single(evening.Memory.History.All);
        Assert.Single(entry.Marks);
        Assert.EndsWith("_marked.wsr", Assert.Single(entry.Recordings), StringComparison.Ordinal);
        Assert.Equal(entry.Recordings.Append(entry.Marks[0].Clip).Order(), RecordingFolder.All(evening.Memory.Recordings).Select(file => file.Name).Order());
        evening.Run(130);
        evening.Race.End();
        Assert.Equal(entry.Recordings, Assert.Single(evening.Memory.History.All).Recordings);
        using var replay = new ReplayReader(Path.Combine(evening.Memory.Recordings, entry.Recordings[0]));
        Assert.InRange(replay.EndSessionTime, 129.9, 130.1);
    }

    [Fact]
    public void Erasing_a_session_takes_everything_about_it()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(100);
        evening.Race.Events.Add(RaceEventKind.DriverMark, evening.Race.Me);
        evening.Run(130);
        evening.Race.End();
        evening.Memory.Marks.Set(new DriverMark(Sim.IRacing, 1003, "Somebody", "late braker", DateTimeOffset.Now));
        Assert.True(evening.Memory.IsRecorded(evening.Memory.History.All[0]));
        evening.Memory.Erase(evening.Memory.History.All[0]);
        Assert.Empty(evening.Memory.History.All);
        Assert.Equal([Path.Combine(_folder, "drivers.json")], FilesOfSessions());
    }

    [Fact]
    public void A_whole_race_can_be_given_to_others_without_names()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(130);
        evening.Race.End();
        var (entry, worked) = (evening.Memory.History.All[0], false);
        evening.Memory.CopyForOthers(entry, done => worked = done);
        Assert.True(worked);
        using var replay = new ReplayReader(Path.Combine(evening.Memory.Reports, entry.Recordings[0]));
        replay.JumpTo(100);
        Assert.Equal((Games.ReadResult.Fresh, "Driver 1"), (replay.Read(new Frame()), replay.Info.Driver(0)!.Name));
        File.WriteAllText(Path.Combine(evening.Memory.Recordings, entry.Recordings[0]), "no recording any more");
        evening.Memory.CopyForOthers(entry, done => worked = done);
        Assert.False(worked);                       // the page must not wait for ever
        evening.Memory.EraseAll();
        Assert.False(evening.Memory.IsRecorded(entry));
    }

    [Fact]
    public void Erasing_all_sessions_keeps_marks_and_what_was_learned()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(130);
        evening.Race.End();
        evening.Memory.Marks.Set(new DriverMark(Sim.IRacing, 1003, "Somebody", "", DateTimeOffset.Now));
        evening.Memory.Knowledge.Save(new("pace", Sim.IRacing), new Learned([1], []), LearnedJson.Default.Learned);
        evening.Memory.EraseAll();
        Assert.Empty(evening.Memory.History.All);
        Assert.Equal(["drivers.json"], FilesOfSessions().Select(Path.GetFileName));
        // The demo race has taught the track, too.
        Assert.Contains("pace.json", Directory.EnumerateFiles(Path.Combine(_folder, "knowledge"), "*", SearchOption.AllDirectories).Select(Path.GetFileName));
    }

    [Fact]
    public void Past_sessions_come_newest_first_and_without_waiting_for_all_of_them()
    {
        var jobs = new Later();
        var folder = Path.Combine(_folder, "history");
        Directory.CreateDirectory(folder);
        for (var i = 0; i < 120; i++) File.WriteAllText(Path.Combine(folder, $"26{1 + (i / 28):00}{1 + (i % 28):00}-200000.json"), $"{{ \"Id\": \"26{1 + (i / 28):00}{1 + (i % 28):00}-200000\", \"Laps\": {i} }}");
        File.WriteAllText(Path.Combine(folder, "261231-200000.json"), "{ broken");
        var history = new HistoryStore(folder, jobs);
        Assert.Empty(history.All);
        jobs.One();
        Assert.Equal((49, false, 119), (history.All.Count, history.IsComplete, history.All[0].Laps));
        history.Add(new SessionRecord { Id = "270101-200000", Laps = 7 });
        jobs.Finish();
        Assert.Equal((121, true, 7, 0), (history.All.Count, history.IsComplete, history.All[0].Laps, history.All[^1].Laps));
    }

    [Fact]
    public void Numbers_that_nobody_knows_are_empty_in_the_file_and_unknown_again_after_reading()
    {
        var history = new HistoryStore(_folder, RunAtOnce.Instance);
        history.Add(new SessionRecord { Id = "261224-200000", BestLap = 101.32934f, AirTemp = float.NaN });
        var text = File.ReadAllText(Path.Combine(_folder, "261224-200000.json"));
        Assert.Contains("\"BestLap\": 101.329,", text, StringComparison.Ordinal);
        Assert.Contains("\"AirTemp\": null,", text, StringComparison.Ordinal);
        Assert.True(float.IsNaN(new HistoryStore(_folder, RunAtOnce.Instance).All.Single().AirTemp));
    }

    [Fact]
    public void An_entry_of_an_older_version_gets_start_values_for_what_it_does_not_have()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "261224-200000.json"), "{ \"Id\": \"261224-200000\", \"Laps\": 7 }");
        var entry = Assert.Single(new HistoryStore(_folder, RunAtOnce.Instance).All);
        Assert.Equal((7, -1, "", 0, 0), (entry.Laps, entry.Stops, entry.Track, entry.Recordings.Count, entry.Marks.Count));
        Assert.True(float.IsNaN(entry.BestLap));
    }

    [Fact]
    public void Letters_of_other_languages_stay_readable_in_the_files()
    {
        new HistoryStore(_folder, RunAtOnce.Instance).Add(new SessionRecord { Id = "261224-200000", Track = "Nürburgring", People = [new(0, "山田 \"Žuki\"", "", "7", "GT3", 1, [])] });
        var text = File.ReadAllText(Path.Combine(_folder, "261224-200000.json"));
        Assert.Contains("\"Track\": \"Nürburgring\",\n", text, StringComparison.Ordinal);
        Assert.Contains("    {\"DriverId\":0,\"Name\":\"山田 \\\"Žuki\\\"\",", text, StringComparison.Ordinal);
        Assert.Equal("山田 \"Žuki\"", new HistoryStore(_folder, RunAtOnce.Instance) is var again && again.Open("261224-200000") is null ? again.Open("261224-200000")!.People[0].Name : "");
    }

    // ---- marked drivers ----

    [Fact]
    public void A_marked_driver_is_found_again_by_number_in_iracing_and_by_name_elsewhere()
    {
        var marks = new DriverMarks(_folder, RunAtOnce.Instance);
        marks.Set(new DriverMark(Sim.IRacing, 1003, "Old Name", "brakes late", DateTimeOffset.Now));
        marks.Set(new DriverMark(Sim.LeMansUltimate, 0, "Eva Silva", "", DateTimeOffset.Now));
        marks = new DriverMarks(_folder, RunAtOnce.Instance);
        DriverEntry[] drivers = [new() { CarIndex = 7, DriverId = 1003, Name = "New Name" }, new() { CarIndex = 8, DriverId = 55, Name = "Eva Silva" }, new() { CarIndex = 9, DriverId = 0, Name = "Eva Silva" }];
        Assert.Equal([7], marks.CarsIn(new RaceInfo { Sim = Sim.IRacing, Drivers = drivers }));
        Assert.Equal([9], marks.CarsIn(new RaceInfo { Sim = Sim.LeMansUltimate, Drivers = drivers }));
        Assert.Equal("brakes late", marks.Of(Sim.IRacing, 1003, "")!.Note);
    }

    [Fact]
    public void Somebody_who_is_no_longer_marked_is_in_no_file()
    {
        var marks = new DriverMarks(_folder, RunAtOnce.Instance);
        var mark = new DriverMark(Sim.LeMansUltimate, 0, "Eva Silva", "note", DateTimeOffset.Now);
        marks.Set(mark);
        marks.Set(mark with { Note = "another note" });
        Assert.Equal("another note", Assert.Single(marks.All).Note);
        marks.Remove(mark);
        Assert.Empty(marks.All);
        Assert.DoesNotContain("Silva", string.Concat(Directory.EnumerateFiles(_folder).Select(File.ReadAllText)), StringComparison.Ordinal);
    }

    [Fact]
    public void Marks_from_the_old_app_do_not_overwrite_notes()
    {
        var marks = new DriverMarks(_folder, RunAtOnce.Instance);
        marks.Set(new DriverMark(Sim.IRacing, 5, "Eva", "my note", DateTimeOffset.Now));
        marks.Add([new(Sim.IRacing, 5, "", "", default), new(Sim.IRacing, 6, "", "", default), new(Sim.IRacing, 6, "", "", default)]);
        Assert.Equal([(5, "my note"), (6, "")], marks.All.Select(mark => (mark.DriverId, mark.Note)));
    }

    [Fact]
    public void A_list_of_marks_that_cannot_be_read_is_kept_and_mentioned()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "drivers.json"), "[ { \"Sim\": ");
        var marks = new DriverMarks(_folder, RunAtOnce.Instance);
        Assert.Empty(marks.All);
        Assert.Contains("could not be read", marks.Problem, StringComparison.Ordinal);
        Assert.Contains(Directory.GetFiles(_folder), file => file.Contains("unreadable", StringComparison.Ordinal));
        marks.Set(new DriverMark(Sim.IRacing, 5, "Eva", "", DateTimeOffset.Now));
        Assert.Equal("", marks.Problem);
        File.WriteAllText(Path.Combine(_folder, "drivers.json"), "[ {");
        File.Delete(Path.Combine(_folder, "drivers.json.unreadable"));
        Directory.CreateDirectory(Path.Combine(_folder, "drivers.json.unreadable"));        // not even a copy can be made: the app starts all the same
        Assert.Equal("Your marked drivers could not be read.", new DriverMarks(_folder, RunAtOnce.Instance).Problem);
    }

    /// <summary>One wrong letter in the file is enough for that. The app reads it at its start, and an error there would leave him without the app for good.</summary>
    [Fact]
    public void A_marked_driver_who_has_lost_his_name_does_not_keep_the_app_from_starting()
    {
        File.WriteAllText(Path.Combine(_folder, "drivers.json"), """[ { "Sim": "LeMansUltimate", "DriverId": 0, "Nane": "Eva Silva", "Note": "" }, null, { "Sim": "IRacing", "DriverId": 7, "Name": "Ben", "Mote": "" }, { "Sim": "IRacing", "DriverId": 5, "Name": "Ada", "Note": "brakes late" } ]""");
        Assert.Equal([(7, "Ben", ""), (5, "Ada", "brakes late")], new DriverMarks(_folder, RunAtOnce.Instance).All.Select(mark => (mark.DriverId, mark.Name, mark.Note)));
    }

    [Fact]
    public void A_driver_with_a_new_note_stays_where_he_is_in_the_list()
    {
        var marks = new DriverMarks(_folder, RunAtOnce.Instance);
        foreach (var id in (long[])[1, 2, 3]) marks.Set(new DriverMark(Sim.IRacing, id, "", "", DateTimeOffset.Now));
        marks.Set(marks.Of(Sim.IRacing, 2, "")! with { Note = "brakes late" });
        Assert.Equal([(3, ""), (2, "brakes late"), (1, "")], marks.All.Select(mark => (mark.DriverId, mark.Note)));
    }

    /// <summary>Both are signed in for days, each with his own copy of the app on the shared folder.</summary>
    [Fact]
    public void Two_users_of_one_folder_keep_the_marks_of_both()
    {
        var (anna, ben) = (new DriverMarks(_folder, RunAtOnce.Instance), new DriverMarks(_folder, RunAtOnce.Instance));
        // On an older Windows two files written within sixteen milliseconds have the same time. No two people are that quick.
        const int aMoment = 20;
        anna.Set(new DriverMark(Sim.IRacing, 1, "", "brakes late", DateTimeOffset.Now));
        Thread.Sleep(aMoment);
        ben.Set(new DriverMark(Sim.IRacing, 2, "", "", DateTimeOffset.Now));
        Thread.Sleep(aMoment);
        anna.Remove(new DriverMark(Sim.IRacing, 2, "", "", default));
        Thread.Sleep(aMoment);
        ben.Add([new(Sim.IRacing, 3, "", "", default)]);
        Assert.Equal([(1, "brakes late"), (3, "")], new DriverMarks(_folder, RunAtOnce.Instance).All.Select(mark => (mark.DriverId, mark.Note)));
    }

    [Fact]
    public void Marks_that_cannot_be_saved_are_not_passed_over_in_silence()
    {
        var marks = new DriverMarks(RefusingDisk(), RunAtOnce.Instance);
        marks.Set(new DriverMark(Sim.IRacing, 5, "Eva", "", DateTimeOffset.Now));
        Assert.Single(marks.All);
        Assert.Contains("could not be saved", marks.Problem, StringComparison.Ordinal);
    }

    // ---- reports ----

    [Fact]
    public void A_report_tells_what_was_shown_but_not_who_drove()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(100);
        var folder = "";
        evening.Memory.Report(evening.Race, "relative:3", [.. ShownText.In("relative", Overlay("3", "H. Tanaka", "GT3", "+1.4")), .. ShownText.In("standings", Overlay("P1", "TAN", "Demo GT3", "1:42.318"))], saved => folder = saved!);
        var text = File.ReadAllText(Path.Combine(folder, "report.txt"));
        Assert.Contains("  3 | (name) | GT3 | +1.4", text, StringComparison.Ordinal);
        Assert.Contains("  P1 | (name) | Demo GT3 | 1:42.318", text, StringComparison.Ordinal);
        Assert.Contains("car 3, number 24, GT3", text, StringComparison.Ordinal);
        foreach (var driver in evening.Simulator.Info.Drivers) Assert.DoesNotContain(driver!.Name, text, StringComparison.Ordinal);
        Assert.DoesNotContain(_folder, text, StringComparison.Ordinal);
        using var replay = new ReplayReader(Path.Combine(folder, "last-minutes.wsr"));
        Assert.InRange(replay.EndSessionTime, 99.9, 100.1);
    }

    [Theory]
    [InlineData("Costa", true)]
    [InlineData("COS", true)]           // three letters for the standings
    [InlineData("A. Cos…", true)]
    [InlineData("Cadillac GTP", false)] // the car, although a team is called like it
    [InlineData("Boxers", true)]        // but another word of the team name
    [InlineData("山", true)]
    [InlineData("Li Wu", true)]
    [InlineData("H", false)]            // a tyre, although somebody has it between his names
    [InlineData("P12 IN", false)]
    [InlineData("1:42.318", false)]
    public void Names_are_recognised_however_an_overlay_cuts_them(string shown, bool isName)
    {
        var info = new RaceInfo
        {
            Drivers = [new DriverEntry { Name = "Ana Costa", TeamName = "Cadillac Boxers", CarName = "Cadillac V-Series", ClassName = "GTP" }, new DriverEntry { Name = "山田太郎", TeamName = "" }, new DriverEntry { Name = "Li Wu" }, new DriverEntry { Name = "J. H. Smith" }],
        };
        Assert.Equal(isName ? "(name)" : shown, ReportText.WithoutNames(shown, ReportText.BeginningsOfNames(info)));
    }

    /// <summary>rFactor 2 has no names of models: its reader gives the name of the entry, which is the team.</summary>
    [Fact]
    public void A_car_that_is_called_like_its_team_does_not_give_the_team_away()
    {
        using var evening = new Evening(_folder, Small with { Sim = Sim.RFactor2 });
        var facts = evening.Simulator.Info with
        {
            Drivers = [.. evening.Simulator.Info.Drivers.Select(driver => driver! with { TeamName = $"Smith Family {driver.CarIndex}", CarName = $"Smith Family {driver.CarIndex}", CarPath = $"Smith Family {driver.CarIndex}" })],
            PlayerCar = evening.Simulator.Info.PlayerCar with { Path = "Smith Family 4", Name = "Smith Family 4" },
        };
        evening.Run(130, facts);
        evening.Memory.Report(evening.Race, "relative:2", [new ShownText("relative", new Box(0, 0, 50, 10), "Smith Fam")], _ => { });
        evening.Race.End();
        evening.Memory.CopyForOthers(evening.Memory.History.All[0], _ => { });
        Assert.DoesNotContain("Smith", File.ReadAllText(Assert.Single(Directory.GetFiles(evening.Memory.Reports, "*.txt", SearchOption.AllDirectories))), StringComparison.OrdinalIgnoreCase);
        var copies = Directory.GetFiles(evening.Memory.Reports, "*.wsr", SearchOption.AllDirectories);
        Assert.Equal(2, copies.Length);
        foreach (var copy in copies)
        {
            Assert.DoesNotContain("smith", Path.GetFileName(copy), StringComparison.OrdinalIgnoreCase);
            using var stream = File.OpenRead(copy);
            foreach (var place in RecordingFile.Parts(stream).Where(place => place.Kind != PartKind.Frames)) Assert.DoesNotContain("Smith", Encoding.UTF8.GetString(RecordingFile.TextOf(RecordingFile.Read(stream, place))), StringComparison.OrdinalIgnoreCase);
            using var replay = new ReplayReader(copy);
            replay.Read(evening.Frame);
            Assert.Equal((replay.Info.Driver(4)!.CarPath, 8), (replay.Info.PlayerCar.Path, replay.Info.Drivers.Select(driver => driver!.CarPath).Distinct().Count()));     // still eight different cars
        }
    }

    // ---- numbers for summaries ----

    [Fact]
    public void Stints_are_added_up_from_the_laps_that_count()
    {
        LapRecord Lap(int number, float time, LapMarks marks, float fuel, char tyre) => new(number, time, marks, number * 100, tyre, 1, 1, 1, fuel, 50, float.NaN, 30, 0);
        var stints = SessionNumbers.StintsOf(
        [
            Lap(1, 110, LapMarks.First, 3.1f, 'M'), Lap(2, 100, LapMarks.None, 3.0f, 'M'), Lap(3, 102, LapMarks.None, 3.2f, 'M'), Lap(4, 130, LapMarks.In, 3.0f, 'M'),
            Lap(5, 140, LapMarks.Out, 2.0f, 'W'), Lap(6, 120, LapMarks.FreshTyres, 2.9f, 'W'), Lap(7, 119, LapMarks.None, 2.8f, 'W'),
        ]);
        Assert.Equal([new StintNumbers(1, 4, 'M', 2, 101, 100, 3.1f), new StintNumbers(5, 7, 'W', 1, 119, 119, 2.9f)], stints);
    }

    [Fact]
    public void A_session_of_more_than_ten_laps_leaves_its_numbers_without_names()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(100);
        for (var lap = 1; lap <= 12; lap++) evening.Race.Laps[4].Add(new LapRecord(lap, 100 + (lap / 10f), lap == 1 ? LapMarks.First | LapMarks.Out : LapMarks.None, lap * 100, 'M', 1, (short)lap, (short)lap, float.NaN, 60 - lap, float.NaN, 30, 0));
        evening.Race.Pits[4].Add(new PitStop(6, 600, 61.5f, 32, 'M', 'M', false, 40.25f, float.NaN, true, 14, 2.5f));
        evening.Race.Pits[4].Add(new PitStop(9, 900, 27, 0, 'M', 'M', false, 0, float.NaN, false, float.NaN, float.NaN));
        evening.Race.End();
        var entry = evening.Memory.History.All[0];
        Assert.Equal([Path.Combine("demo-park-full", "demo-gt3", entry.Id + ".json")], entry.Numbers);
        var text = File.ReadAllText(Path.Combine(_folder, "summaries", entry.Numbers[0]));
        Assert.Contains("    {\"lap\":12,\"seconds\":101.2,\"tyre\":\"medium\",\"tyreLaps\":12,\"fuelLeftLitres\":48,\"trackCelsius\":30,\"wetnessStep\":1}", text, StringComparison.Ordinal);     // the unknown fuel use is left out
        Assert.Contains("\"marks\":\"Out, First\"", text, StringComparison.Ordinal);
        Assert.Contains("{\"lap\":6,\"laneSeconds\":61.5,\"standingSeconds\":32,\"fromPitEntryToStandingSeconds\":14,\"standingAfterTheWorkSeconds\":2.5,\"newTyres\":true,", text, StringComparison.Ordinal);
        Assert.Contains("{\"lap\":9,\"laneSeconds\":27,\"driveThrough\":true}", text, StringComparison.Ordinal);
        foreach (var driver in evening.Simulator.Info.Drivers) Assert.DoesNotContain(driver!.Name, text, StringComparison.Ordinal);
        evening.Memory.Erase(entry);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_folder, "summaries"), "*", SearchOption.AllDirectories));
    }

    // ---- one small file for each race ----

    /// <summary>The driver's wish: one file for each race, with the number of the race for its name and always the same keys.</summary>
    [Fact]
    public void Every_race_leaves_one_small_file_with_the_same_keys_and_no_names()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(100);
        Drive(evening, 4);
        evening.Race.Pits[4].Add(new PitStop(3, 300, 61.5f, 32, 'M', 'M', false, 40.25f, float.NaN, true, 14, 2.5f));
        evening.Race.End();
        var entry = evening.Memory.History.All[0];
        // Too short for the long list of numbers, but not for this.
        Assert.Empty(entry.Numbers);
        IRaceArchive archive = evening.Memory;
        var text = archive.RaceOf(entry)!;
        Assert.Equal(text, File.ReadAllText(Path.Combine(_folder, "races_summary", entry.Id + ".json")));
        using var json = JsonDocument.Parse(text);
        Assert.Equal(["format", "session_id", "date", "game", "track", "car", "class", "summary", "next_time", "result", "pace", "setup", "weather", "fuel_and_stops", "incidents_by_turn", "lost_by_turn_s_per_lap"],
            json.RootElement.EnumerateObject().Select(key => key.Name));
        Assert.Equal(32.0, json.RootElement.GetProperty("fuel_and_stops").GetProperty("stops")[0].GetProperty("stood_s").GetDouble());
        foreach (var driver in evening.Simulator.Info.Drivers) Assert.DoesNotContain(driver!.Name, text, StringComparison.Ordinal);
        Assert.False(archive.HasRaceText(entry));
        archive.KeepRaceText(entry, new RaceText("Long fast corners, and the car was calm.", ["Brake later into T5."], "One step less wing.", "It got cooler."));
        Assert.True(archive.HasRaceText(entry));
        using var written = JsonDocument.Parse(archive.RaceOf(entry)!);
        Assert.Equal(("Long fast corners, and the car was calm.", "Brake later into T5.", "One step less wing.", "It got cooler."), (written.RootElement.GetProperty("summary").GetString(),
            written.RootElement.GetProperty("next_time")[0].GetString(), written.RootElement.GetProperty("setup").GetProperty("notes").GetString(), written.RootElement.GetProperty("weather").GetProperty("notes").GetString()));
        Assert.Equal(json.RootElement.EnumerateObject().Select(key => key.Name), written.RootElement.EnumerateObject().Select(key => key.Name));
        // For the next race here, not for the one that is still on.
        Assert.Empty(archive.EarlierRaces(entry.Sim, entry.TrackKey, entry.CarPath, 3));
        evening.Next(Small with { Seed = 99 });
        evening.Run(10);
        Assert.Single(archive.EarlierRaces(entry.Sim, entry.TrackKey, entry.CarPath, 3));
        Assert.Empty(archive.EarlierRaces(entry.Sim, "another", entry.CarPath, 3));
        evening.Memory.Erase(entry);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_folder, "races_summary")));
    }

    /// <summary>The others come home after him, and the numbers are written once more.</summary>
    [Fact]
    public void What_somebody_has_written_about_a_race_stays_when_its_numbers_change()
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(100);
        Drive(evening, 5);
        evening.Race.Keep();
        var entry = evening.Memory.History.All[0];
        evening.Memory.KeepRaceText(entry, new RaceText("Good.", ["Less wing."], "", ""));
        evening.Run(120);
        evening.Race.End();
        using var json = JsonDocument.Parse(evening.Memory.RaceOf(entry)!);
        Assert.Equal(("Good.", "Less wing."), (json.RootElement.GetProperty("summary").GetString(), json.RootElement.GetProperty("next_time")[0].GetString()));
    }

    [Theory]
    [InlineData("iracing-81234567-2", 1, "81234567.json")]
    [InlineData("iracing-81234567-3", 2, "81234567-3.json")]
    [InlineData("", 1, "261224-203015.json")]
    public void The_file_has_the_number_that_the_game_gives_the_race(string key, int races, string file)
    {
        var info = RaceInfo.Empty with { Sessions = [new SessionItem(0, SessionKind.Practice, "PRACTICE", 600, -1), .. Enumerable.Range(1, races).Select(index => new SessionItem(index, SessionKind.Race, "RACE", 600, -1))] };
        Assert.Equal(file, RaceSummary.FileOf(new SessionRecord { Id = "261224-203015", EventKey = key, SessionIndex = key.Length > 0 ? key[^1] - '0' : 1, Kind = SessionKind.Race }, info));
    }

    [Fact]
    public void A_text_has_at_most_two_hundred_words_and_ends_with_a_whole_sentence()
    {
        var text = string.Join(' ', Enumerable.Range(1, 40).Select(number => $"This is the sentence number {number}."));
        var kept = RaceSummary.Short(text);
        Assert.Equal((198, true), (kept.Split(' ').Length, kept.EndsWith("number 33.", StringComparison.Ordinal)));
        Assert.Equal("One. Two.", RaceSummary.Short(" One.\n Two. "));
    }

    [Theory]
    [InlineData(0.42f, "T1")]
    [InlineData(0.6f, "after T1")]
    [InlineData(0.9f, "T2")]
    public void What_went_wrong_has_the_name_of_a_turn(float place, string name)
    {
        TurnZone[] zones = [new(1, 0.4f, 0.5f), new(2, 0.85f, 0.95f)];
        Assert.Equal(name, RaceSummary.TurnOf(zones, place).Name);
    }

    /// <summary>On a new track nobody knows the turns before two clean laps.</summary>
    [Theory]
    [InlineData(0.152f, "at 15 % of the lap")]
    [InlineData(0.13f, "at 15 % of the lap")]
    [InlineData(0.99f, "at 0 % of the lap")]
    [InlineData(float.NaN, "somewhere")]
    public void Without_turns_it_is_a_share_of_the_lap(float place, string name) => Assert.Equal(name, RaceSummary.TurnOf([], place).Name);

    /// <summary>A file that somebody has changed by hand must not stop anything.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("[1]")]
    [InlineData("{\"summary\": 5}")]
    [InlineData("{\"summary\": \"Good.\", \"next_time\": {}}")]
    public void A_broken_file_has_no_words(string file) => Assert.Null(RaceSummary.TextIn(System.Text.Encoding.UTF8.GetBytes(file)));

    /// <summary>rFactor 2 calls a car like its team or its driver, and this file can be given to others.</summary>
    [Fact]
    public void The_numbers_do_not_tell_a_team_as_the_name_of_a_car()
    {
        using var evening = new Evening(_folder, Small with { Sim = Sim.RFactor2 });
        var info = evening.Simulator.Info;
        info = info with
        {
            Drivers = [.. info.Drivers.Select(driver => driver! with { TeamName = $"Smith Family {driver.CarIndex}", CarName = $"Smith Family {driver.CarIndex}" })],
            PlayerCar = info.PlayerCar with { Name = "Smith Family 4" },
        };
        evening.Run(100, info);
        Drive(evening, 12);
        evening.Race.End();
        var text = ((IRaceArchive)evening.Memory).NumbersOf(evening.Memory.History.All[0])!;
        Assert.Contains("\"classRivals\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Smith", text, StringComparison.Ordinal);
        Assert.Contains("\"car\":\"GT3\"", text.Replace("\": \"", "\":\"", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    /// <summary>The name of the file tells where a setup was bought, and this file can be given to others.</summary>
    [Fact]
    public void The_numbers_call_a_setup_as_the_shelf_does_and_never_by_its_file()
    {
        using var evening = new Evening(_folder, Small);
        evening.Memory.NameOfSetup = sheet => sheet.Name == "SHOP_quali" ? "setup B" : "";
        var info = evening.Simulator.Info;
        info = info with { PlayerCar = info.PlayerCar with { SetupName = "SHOP_quali" }, Setup = new SetupSheet("demogt3", "SHOP_quali", 1, new Dictionary<string, string> { ["Chassis/Rear/WingAngle"] = "7.5 degrees" }) };
        evening.Run(100, info);
        Drive(evening, 12);
        evening.Race.End();
        var text = ((IRaceArchive)evening.Memory).NumbersOf(evening.Memory.History.All[0])!;
        using var json = JsonDocument.Parse(text);
        Assert.Equal("setup B", json.RootElement.GetProperty("session").GetProperty("setup").GetString());
        Assert.DoesNotContain("SHOP", text, StringComparison.Ordinal);
        Assert.DoesNotContain("7.5 degrees", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_race_is_told_about_after_the_flag_and_settled_when_the_others_are_home()
    {
        using var evening = new Evening(_folder, Small with { RaceSeconds = 100 });
        IRaceArchive archive = evening.Memory;
        evening.Run(100);
        Drive(evening, 12);
        evening.Race.Keep();
        var version = archive.Version;
        Assert.Empty(archive.Newest(5));                    // it has an entry for the case that the PC fails, but still goes on
        var flag = 100;
        while (!evening.Race.Laps[4].Finished) evening.Run(++flag);
        evening.Run(flag + 10);
        var race = Assert.Single(archive.Newest(5));
        Assert.Equal((true, false), (archive.Version > version, archive.IsSettled(race)));
        archive.KeepSummary(race, "Good.");
        Assert.Equal((true, "Good."), (archive.HasSummary(race), evening.Memory.SummaryOf(race)));
        evening.Run(flag + 190);
        Assert.True(archive.IsSettled(race));
        // Whoever goes on to the next session finds the last one settled at once.
        evening.Next(Small with { Seed = 99 });
        evening.Run(30);
        Assert.True(archive.IsSettled(Assert.Single(archive.Newest(5))));
    }

    private static void Drive(Evening evening, int laps)
    {
        for (var lap = 1; lap <= laps; lap++) evening.Race.Laps[4].Add(new LapRecord(lap, 100, LapMarks.None, lap * 100, 'M', 1, 1, 1, 3, 50, float.NaN, 30, 0));
    }

    /// <summary>What we count as our fifth corner is often called turn 7 by everybody else.</summary>
    [Theory]
    [InlineData(PlaceKind.Turn, 7, "", "turn 7")]
    [InlineData(PlaceKind.StraightAfterTurn, 7, "", "after turn 7")]
    [InlineData(PlaceKind.Turn, 0, "Les Combes", "Les Combes")]
    [InlineData(PlaceKind.Turn, 0, "", null)]
    [InlineData(PlaceKind.Share, 0, "", null)]
    public void A_corner_has_a_number_only_when_it_is_the_official_one(PlaceKind kind, int turn, string name, string? words) =>
        Assert.Equal(words, SessionNumbers.WordsFor(new Place(kind, turn, name, 0.4f)));

    /// <summary>Twice on one evening is perhaps only a bad evening, however unlikely it looks. The file says the same as the rest of the app.</summary>
    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(3, 2, true)]
    public void Trouble_at_a_place_is_called_proven_only_after_three_times_on_two_evenings(int times, int evenings, bool proven)
    {
        using var evening = new Evening(_folder, Small);
        evening.Run(100);
        var numbers = SessionNumbers.Of(evening.Race, 4, new SessionRecord { Id = "one" }) with { HotSpots = [new(new HotSpot(0.3f, times, 4, evenings, 0.01f, Condition.None), 0.3f, null)] };
        Assert.Contains($"\"chanceThatItIsLuck\":0.01,\"proven\":{(proven ? "true" : "false")}", Encoding.UTF8.GetString(numbers.ToJson([])), StringComparison.Ordinal);
    }

    [Fact]
    public void Ten_laps_are_too_few_for_a_summary_and_a_switch_turns_them_off()
    {
        foreach (var (laps, on) in new[] { (10, true), (12, false) })
        {
            var folder = Path.Combine(_folder, $"{laps}");
            using var evening = new Evening(folder, Small);
            evening.Memory.Apply(new AppSettings { SetupLab = new SetupLabSettings { Summaries = on } });
            evening.Run(100);
            Drive(evening, laps);
            evening.Race.End();
            Assert.False(Directory.Exists(Path.Combine(folder, "summaries")));
        }
    }

    // ---- helpers ----

    private static SessionRecord Opened(RaceMemory memory, string id)
    {
        memory.History.Open(id);
        return memory.History.Open(id)!;
    }

    private static DisplayList Overlay(params string[] cells)
    {
        var list = new DisplayList();
        list.Begin(400, 40, Rgba.Black);
        var font = new FontSet([new BuiltInFonts()], BuiltInFonts.Family).Get(BuiltInFonts.Family, 500, 14);
        list.Text(new Box(0, 0, 400, 14), "HEADER", font, Rgba.White);
        for (var i = cells.Length - 1; i >= 0; i--) list.Text(new Box(i * 80, 18 + (i % 2), 80, 20), cells[i], font, Rgba.White);
        return list;
    }

    /// <summary>The app with an invented race: what the race loop does, step by step.</summary>
    private sealed class Evening : IDisposable
    {
        public Evening(string folder, DemoScript script)
        {
            Memory = new RaceMemory(folder, RunAtOnce.Instance);
            Memory.Apply(new AppSettings());
            Race = new RaceState(Memory.Recorder.Listen(Memory.Knowledge));
            Simulator = new RaceSimulator(script);
            _ = Memory.History.All;
        }

        public RaceMemory Memory { get; }
        public RaceState Race { get; }
        public RaceSimulator Simulator { get; private set; }
        public Frame Frame { get; } = new();
        private double _before;

        public void Run(double until, RaceInfo? info = null) => Simulator.RunUntil(until, 0.25, Frame, _ => Take(_before + Frame.Clock, info));

        /// <summary>Another session of the same evening.</summary>
        public void Next(DemoScript script) => (_before, Simulator) = (Frame.Clock, new RaceSimulator(script));

        public void Take(double clock, RaceInfo? info = null)
        {
            Frame.Clock = clock;
            Memory.Before(Race, Frame, info ?? Simulator.Info);
            Race.Update(Frame, info ?? Simulator.Info);
            Memory.After(Race);
        }

        public void Dispose() => Memory.Dispose();
    }
}
