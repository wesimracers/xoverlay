using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests;

/// <summary>The driver's own voice from one evening to the next, and what else is said before and after the driving.</summary>
public sealed class DirectorNoteTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wsr-notes-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private VoiceNotes Notes => new(_folder, RunAtOnce.Instance);

    private static byte[] Voice(int seconds, byte mark = 1)
    {
        var pcm = new byte[seconds * 16000 * 2];
        Array.Fill(pcm, mark);
        return pcm;
    }

    /// <summary>He stands on the grid; nothing is driven.</summary>
    private DirectorRace OnTheGrid() => new(DirectorRace.Calm with { Formation = 400 }, notes: Notes)
    {
        Game = frame => (frame.Phase, frame.Player.Speed) = (SessionPhase.WarmUp, 0),
    };

    [Fact]
    public void His_note_is_kept_played_once_at_the_next_start_here_and_deleted_for_good()
    {
        // The race is over, he has got out.
        var evening = new DirectorRace(DirectorRace.Calm with { RaceSeconds = 0, RaceLaps = 3 }, notes: Notes);
        evening.Until(() => evening.Race.Laps[evening.Race.Me].Finished, 600, 0.25);
        evening.Run(10);
        evening.Game = frame => frame.Player.Driving = false;
        Assert.True(evening.Until(() => evening.Times("note.ask") == 1, 60), evening.Story());
        Assert.True(evening.Director.ListensForNote);
        evening.Director.KeepNote(Voice(5), 16000);
        evening.Run(5);
        Assert.Equal("radio.copy", evening.Said.Last());
        Assert.False(evening.Director.ListensForNote);
        evening.Run(100);
        Assert.Equal(1, evening.Times("note.ask"));

        var next = OnTheGrid();
        Assert.True(next.Until(() => next.Line.State == LineState.Speaking, 30), next.Story());
        next.Run(12);
        var played = Assert.Single(next.Line.Heard, heard => heard.Call.Name == "note.play");
        Assert.Equal(5 * 16000 * 2, played.Call.Note!.Pcm.Length);
        Assert.True(played.Until - played.From > 5);
        next.Run(60);
        Assert.Equal(1, next.Times("note.play"));

        // "No" while it plays deletes it.
        var last = OnTheGrid();
        Assert.True(last.Until(() => last.Line.State == LineState.Speaking, 30));
        last.Run(3);
        Assert.True(last.Director.Handle(new AppCommand(CommandKind.Dismiss), last.Race));
        Assert.Equal(LineState.Silent, last.Line.State);
        Assert.Empty(Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void The_newest_three_stay_for_this_track_and_car_and_no_note_is_longer_than_twenty_seconds()
    {
        var info = new DirectorRace().Info;
        var notes = Notes;
        for (byte day = 1; day <= 4; day++) notes.Keep(info, Voice(30, day), 16000, new DateTime(2026, 12, day, 21, 0, 0));
        Assert.Equal(3, Directory.EnumerateFiles(_folder, "*.wav", SearchOption.AllDirectories).Count());
        var newest = notes.Newest(info)!;
        Assert.Equal((new DateTime(2026, 12, 4, 21, 0, 0), 20 * 16000 * 2, (byte)4), (newest.At, newest.Pcm.Length, newest.Pcm.Span[1000]));
        Assert.Null(notes.Newest(info with { Track = info.Track with { Key = "elsewhere" } }));
        Assert.Null(notes.Newest(info with { PlayerCar = info.PlayerCar with { Path = "another car" } }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_moment_that_he_has_marked_is_asked_about_when_he_stands_if_somebody_understands_the_answer(bool canThink)
    {
        var race = new DirectorRace();
        race.Director.CanThink = canThink;
        race.To(3, 0.4f);
        Assert.True(race.Director.Handle(new AppCommand(CommandKind.Mark), race.Race));
        race.Run(60);
        Assert.Equal(0, race.Times("mark.ask"));
        race.Game = frame => frame.Player.Driving = false;
        Assert.Equal(canThink, race.Until(() => race.Times("mark.ask") == 1, 60));
        if (!canThink) return;
        Assert.Matches(@"^You marked something .+ on lap three\. What was it\?$", race.Line.Heard.Last(heard => heard.Call.Name == "mark.ask").Text);
        race.Run(150);
        Assert.Equal(1, race.Times("mark.ask"));
    }

    [Fact]
    public void Whoever_holds_the_button_while_he_still_asks_for_a_note_leaves_one()
    {
        var race = new DirectorRace(DirectorRace.Calm with { RaceSeconds = 0, RaceLaps = 3 }, notes: Notes);
        race.Until(() => race.Race.Laps[race.Race.Me].Finished, 600, 0.25);
        race.Run(10);
        race.Game = frame => frame.Player.Driving = false;
        Assert.True(race.Until(() => race.Director.Calls.All.Any(remark => remark is { Call: "note.ask", Fate: Fate.Speaks }), 60), race.Story());
        race.Run(2);
        // He holds the button at the word "button".
        Assert.True(race.Director.ListensForNote);
        race.Line.Stop();
        race.Line.Listening = true;
        race.Run(0.5);
        Assert.True(race.Director.ListensForNote);
    }

    [Fact]
    public void His_note_is_read_once_and_not_with_every_new_text_of_the_game()
    {
        var race = OnTheGrid();
        Notes.Keep(race.Info, Voice(20), 16000, new DateTime(2026, 12, 1, 21, 0, 0));
        race.Run(3);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 20; i++)
        {
            race.Info = race.Info with { Version = race.Info.Version + 1 };
            race.Run(1.1);
        }
        var used = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(used < 4_000_000, $"{used / 1000} kB for twenty new texts");
    }

    [Fact]
    public void A_broken_note_is_passed_over()
    {
        var info = new DirectorRace().Info;
        Notes.Keep(info, Voice(2, 1), 16000, new DateTime(2026, 12, 1, 21, 0, 0));
        Notes.Keep(info, Voice(2, 2), 16000, new DateTime(2026, 12, 2, 21, 0, 0));
        File.WriteAllText(Directory.EnumerateFiles(_folder, "20261202*", SearchOption.AllDirectories).Single(), "no sound");
        Assert.Equal(1, Notes.Newest(info)!.Pcm.Span[1000]);
    }

    [Fact]
    public void In_qualifying_he_is_silent_on_a_fast_lap_and_tells_place_and_time_when_it_is_over()
    {
        var race = new DirectorRace();
        race.Info = race.Info with { Sessions = [race.Info.Sessions[0] with { Kind = SessionKind.Qualifying }] };
        race.Run(700);
        Assert.Empty(race.Said);
        race.Game = frame => frame.Player.Driving = false;
        race.Run(20);
        Assert.Matches("^P two. Your best lap is one fifty point [a-z]+.$", Assert.Single(race.Line.Heard, heard => heard.Call.Name == "lap.qualifying").Text);
        Assert.Single(race.Said);
    }

    [Fact]
    public void In_practice_he_says_once_in_the_garage_what_would_help_him_most()
    {
        var race = new DirectorRace(knowledge: new TestShelf()) { Game = frame => frame.Player.Driving = false };
        race.Info = race.Info with { Sessions = [race.Info.Sessions[0] with { Kind = SessionKind.Practice }] };
        race.Run(60);
        Assert.Equal(["need.first"], race.Said);
        race.Run(100);
        Assert.Single(race.Said);
    }
}
