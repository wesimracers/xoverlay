using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>Which session is this: the question behind every "forget everything". Numbers and text of the game arrive at different moments.</summary>
public sealed class IRacingSessionTests
{
    private static readonly SessionItem Practice = new(0, SessionKind.Practice, "PRACTICE", 7200, -1), Race = new(1, SessionKind.Race, "RACE", 3600, -1);

    private static IRacingEvening TwoSessions()
    {
        var evening = new IRacingEvening();
        evening.Info = evening.Info with { Sessions = [Practice, Race] };
        return evening.StartAt(100);
    }

    [Fact]
    public void The_next_session_begins_when_its_text_has_come()
    {
        var evening = TwoSessions();
        var (first, epoch) = (evening.Frame.SessionId, evening.Race.Epoch);
        Assert.Equal("iracing-71234567-0", evening.Reader.Info.EventKey);
        for (var row = 0; row < 17; row++) Assert.Equal(ReadResult.Nothing, evening.Step(change: truth => truth.SessionIndex = 1));
        evening.Game.WriteText(evening.Text(session: 1));
        Assert.Equal(ReadResult.Fresh, evening.Wait(3, truth => truth.SessionIndex = 1));
        Assert.NotEqual(first, evening.Frame.SessionId);
        Assert.Equal((evening.Frame.SessionId, "iracing-71234567-1", epoch + 1), (evening.Reader.Info.SessionId, evening.Reader.Info.EventKey, evening.Race.Epoch));
        Assert.Equal(SessionKind.Race, evening.Race.Info.Session(evening.Frame.SessionIndex)!.Kind);
    }

    /// <summary>All qualify at the same time, and each of them has the track for himself. iRacing tells the place of every car all the same, so Relative, map and warnings had shown cars that nobody could see.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void In_a_lone_qualifying_nobody_else_is_on_his_road(bool alone)
    {
        var evening = new IRacingEvening();
        evening.Info = evening.Info with { Sessions = [new SessionItem(0, SessionKind.Qualifying, alone ? "LONE QUALIFY" : "OPEN QUALIFY", 900, -1) { Alone = alone }] };
        evening.StartAt(100);
        var (others, met) = (0, 0);
        evening.Until(220, 0.1, () =>
        {
            for (var car = 0; car < evening.Frame.CarCount; car++) others += car != evening.Race.Me && evening.Frame.Cars[car].InWorld ? 1 : 0;
            met += evening.Race.Relative.Ahead.Length + evening.Race.Relative.Behind.Length + evening.Race.Traffic.FasterBehind.Length + evening.Race.Traffic.Hazards.Length;
        });
        Assert.Equal((alone, true, SessionKind.Qualifying), (evening.Race.Session.Alone, evening.Frame.PlayerCar.InWorld, evening.Race.Session.Kind));
        Assert.Equal((alone, alone), (others == 0, met == 0));
        // In the timing they all are, from the first second on.
        Assert.Equal(evening.Info.Drivers.Count(static driver => driver is { IsPaceCar: false, IsSpectator: false }), evening.Race.Standings.Classes.ToArray().Sum(static table => table.Count));
    }

    [Fact]
    public void A_text_that_never_comes_does_not_hold_the_race_up_for_ever()
    {
        var evening = TwoSessions();
        var first = evening.Frame.SessionId;
        Assert.Equal(ReadResult.Nothing, evening.Wait(500, truth => truth.SessionIndex = 1));
        Assert.Equal(ReadResult.Fresh, evening.Wait(110, truth => truth.SessionIndex = 1));
        Assert.NotEqual(first, evening.Frame.SessionId);
    }

    [Fact]
    public void A_counter_that_starts_again_in_the_middle_of_a_race_changes_nothing()
    {
        var evening = TwoSessions();
        var (id, version, tick) = (evening.Frame.SessionId, evening.Reader.Info.Version, evening.Frame.Tick);
        evening.Game.Tick = 20;
        Assert.Equal(ReadResult.Fresh, evening.Wait(130));
        Assert.Equal((id, version), (evening.Frame.SessionId, evening.Reader.Info.Version));
        Assert.True(evening.Frame.Tick > tick);
    }

    [Fact]
    public void Leaving_and_coming_back_to_the_same_race_changes_nothing()
    {
        var evening = TwoSessions();
        var (id, epoch) = (evening.Frame.SessionId, evening.Race.Epoch);
        evening.Game.Exists = false;
        Assert.Equal(ReadResult.NoGame, evening.Read());
        evening.Reader.Close();
        evening.Simulator.RunUntil(160, 0.5, evening.Truth, _ => { });
        evening.Game.Exists = true;
        evening.Game.Tick = 5;
        Assert.Equal(ReadResult.Fresh, evening.Wait(5));
        Assert.Equal((id, epoch), (evening.Frame.SessionId, evening.Race.Epoch));
    }

    [Fact]
    public void What_a_closed_game_left_in_the_memory_does_not_count()
    {
        var evening = TwoSessions();
        evening.Reader.Close();
        for (var i = 0; i < 10; i++) Assert.Equal(ReadResult.Nothing, evening.Read());
        evening.Game.Connected = false;
        evening.Game.Publish();
        Assert.Equal(ReadResult.Nothing, evening.Read());
        Assert.Null(evening.Reader.Drive);
    }

    [Fact]
    public void Another_event_is_another_session_also_with_the_same_numbers()
    {
        var evening = TwoSessions();
        var id = evening.Frame.SessionId;
        evening.Reader.Close();
        evening.Game.WriteText(FakeIRacing.Describe(evening.Info, evening.Truth, evening.Truth.PlayerIndex, eventNumber: 71234999));
        evening.Wait(5);
        Assert.NotEqual(id, evening.Frame.SessionId);
        Assert.Equal("iracing-71234999-0", evening.Reader.Info.EventKey);
    }

    [Fact]
    public void Another_car_of_the_driver_is_another_session()
    {
        var evening = TwoSessions();
        var id = evening.Frame.SessionId;
        evening.Game.WriteText(evening.Text().Replace("CarPath: \"demogtp\"", "CarPath: \"demolmp2\"", StringComparison.Ordinal));
        evening.Wait(4);
        Assert.NotEqual(id, evening.Frame.SessionId);
        Assert.Equal("demolmp2", evening.Reader.Info.PlayerCar.Path);
    }

    [Fact]
    public void A_clock_that_goes_back_begins_a_new_session_only_when_it_stays_back()
    {
        var evening = new IRacingEvening().StartAt(200);
        var id = evening.Frame.SessionId;
        Assert.Equal(ReadResult.Nothing, evening.Wait(5, truth => truth.SessionTime -= 100));
        Assert.Equal(ReadResult.Fresh, evening.Step());
        Assert.Equal(id, evening.Frame.SessionId);          // a hiccup
        // The same while we are in doubt for another reason.
        evening.Game.Tick = 20;
        evening.Wait(60);
        evening.Wait(5, truth => truth.SessionTime -= 100);
        Assert.Equal(ReadResult.Fresh, evening.Wait(70));
        Assert.Equal(id, evening.Frame.SessionId);
        Assert.Equal(ReadResult.Fresh, evening.Wait(160, truth => truth.SessionTime -= 100));
        var again = evening.Frame.SessionId;
        Assert.NotEqual(id, again);                         // started again
        Assert.Equal(ReadResult.Fresh, evening.Wait(160, truth => truth.SessionTime -= 180));
        Assert.NotEqual(again, evening.Frame.SessionId);
        Assert.NotEqual(id, evening.Frame.SessionId);
    }

    [Fact]
    public void A_replay_that_is_wound_back_is_not_another_session()
    {
        var evening = TwoSessions();
        evening.StartAt(300);
        var (id, epoch, time) = (evening.Frame.SessionId, evening.Race.Epoch, evening.Frame.SessionTime);
        // Out of the car, with a picture that is two minutes old. In case the clock and the cars go back with it: none of it is live.
        evening.Also = game => game.Set("ReplayFrameNumEnd", 120 * 60);
        Assert.Equal(ReadResult.Nothing, evening.Wait(200, truth => (truth.Player.Driving, truth.SessionTime) = (false, truth.SessionTime - 120)));
        evening.Also = null;
        Assert.Equal(ReadResult.Fresh, evening.Wait(2, truth => truth.Player.Driving = false));
        Assert.Equal((id, epoch), (evening.Frame.SessionId, evening.Race.Epoch));
        Assert.True(evening.Frame.SessionTime > time);
        // The next session begins although the old picture is still on the screen.
        evening.Also = game => game.Set("ReplayFrameNumEnd", 600 * 60);
        evening.Game.WriteText(evening.Text(session: 1));
        Assert.Equal(ReadResult.Fresh, evening.Wait(5, truth => (truth.Player.Driving, truth.SessionIndex, truth.SessionTime) = (false, 1, truth.SessionTime - 300)));
        Assert.NotEqual(id, evening.Frame.SessionId);
        // A session that starts again while nobody drives is another one all the same.
        id = evening.Frame.SessionId;
        evening.Also = null;
        evening.Wait(160, truth => (truth.Player.Driving, truth.SessionIndex) = (false, 1));
        Assert.Equal(id, evening.Frame.SessionId);
        Assert.Equal(ReadResult.Fresh, evening.Wait(200, truth => (truth.Player.Driving, truth.SessionIndex, truth.SessionTime) = (false, 1, truth.SessionTime - 290)));
        Assert.NotEqual(id, evening.Frame.SessionId);
    }

    [Fact]
    public void An_offline_test_has_no_event_key_but_a_session_of_its_own()
    {
        var evening = new IRacingEvening();
        evening.Simulator.Step(0.1, evening.Truth);
        evening.Game.WriteText(FakeIRacing.Describe(evening.Info, evening.Truth, evening.Truth.PlayerIndex, eventNumber: 0));
        Assert.Equal(ReadResult.Fresh, evening.Wait(5));
        Assert.Equal("", evening.Reader.Info.EventKey);
        Assert.NotEqual(0, evening.Frame.SessionId);
    }

    [Fact]
    public void Facts_get_a_new_version_only_when_they_changed()
    {
        var evening = TwoSessions();
        var info = evening.Reader.Info;
        for (var second = 0; second < 5; second++)
        {
            // Results and lap times change all the time: they are not among the facts.
            evening.Simulator.RunUntil(evening.Simulator.Time + 20, 0.5, evening.Truth, _ => { });
            evening.Game.WriteText(evening.Text());
            evening.Wait(4);
        }
        Assert.Same(info, evening.Reader.Info);
        var drivers = evening.Info.Drivers.ToArray();
        drivers[5] = drivers[5]! with { Name = "Second driver" };
        evening.Info = evening.Info with { Drivers = drivers };
        evening.Game.WriteText(evening.Text());
        evening.Wait(4);
        Assert.Equal(info.Version + 1, evening.Reader.Info.Version);
        Assert.Equal("Second driver", evening.Race.Info.Driver(5)!.Name);
        Assert.Same(info.Driver(6), evening.Reader.Info.Driver(6));
    }

    [Fact]
    public void A_text_that_is_still_being_written_is_not_used()
    {
        var evening = TwoSessions();
        var info = evening.Reader.Info;
        // The game writes first and raises the number later. Whoever looks in between sees half of the old and half of the new text.
        var text = evening.Text().Replace("demo-park", "", StringComparison.Ordinal);
        evening.Game.RaiseTextNumber();
        evening.Game.WriteText(text[..(text.Length / 3)], raise: false);
        evening.Step();
        evening.Game.WriteText(text.Replace("RACE", "RACE TWO", StringComparison.Ordinal));
        evening.Step();
        Assert.Same(info, evening.Reader.Info);
        evening.Wait(3);
        Assert.Equal("Race two", evening.Reader.Info.Session(1)!.Name);
        Assert.Equal(info.Drivers.Count, evening.Reader.Info.Drivers.Count);
    }

    [Fact]
    public void Work_on_the_text_never_waits_for_the_race_and_an_old_answer_is_thrown_away()
    {
        var worker = new Later();
        var game = new FakeIRacing();
        var (simulator, truth, frame) = (new RaceSimulator(DemoScript.Busy), new Frame(), new Frame());
        var reader = new IRacingReader(game, NoCars.Instance, worker);
        simulator.Step(1, truth);
        game.WriteText(FakeIRacing.Describe(simulator.Info, truth, truth.PlayerIndex));
        Assert.Equal(ReadResult.Nothing, Rows(20));
        Assert.Equal(1, worker.Count);
        // Before the first text is ready the driver joins another event.
        reader.Close();
        game.WriteText(FakeIRacing.Describe(simulator.Info, truth, truth.PlayerIndex, eventNumber: 555));
        Rows(3);
        Assert.True(worker.One());
        Assert.Equal(ReadResult.Nothing, Rows(1));
        Rows(3);
        Assert.True(worker.One());
        Assert.Equal(ReadResult.Fresh, Rows(1));
        Assert.Equal("iracing-555-0", reader.Info.EventKey);

        ReadResult Rows(int count)
        {
            var last = ReadResult.Nothing;
            for (var i = 0; i < count; i++)
            {
                simulator.Step(1 / 60.0, truth);
                game.Take(truth);
                game.Publish();
                last = reader.Read(frame);
            }
            return last;
        }
    }

    /// <summary>A replay opened from a file, right after a race that was further than the replay is now. Its cars are not taken for real ones: they come apart from the session, with the moment that the picture shows.</summary>
    [Fact]
    public void The_cars_of_a_replay_file_are_never_taken_for_a_running_session()
    {
        var evening = TwoSessions();
        var id = evening.Frame.SessionId;
        evening.Reader.Close();
        evening.Game.WriteText(evening.Text().Replace("SimMode: full", "SimMode: replay", StringComparison.Ordinal));
        evening.Also = game =>
        {
            game.Set("SessionTime", 20.0);
            game.Set("IsReplayPlaying", 1);
            game.Set("ReplayFrameNumEnd", 60 * 600);
            game.Set("ReplaySessionNum", 1);
            game.Set("ReplaySessionTime", 20.0);
            game.Set("CamCarIdx", 3);
        };
        Assert.Equal(ReadResult.Fresh, evening.Wait(20));
        Assert.Null(evening.Reader.Problem);
        Assert.Equal(new ReplayMoment("iracing-71234567-1", 20, 3), evening.Reader.Replay);
        Assert.Equal((0, -1, true, true), (evening.Frame.CarCount, evening.Frame.PlayerIndex, evening.Frame.Player.InReplay, evening.Frame.SessionId != id && evening.Frame.SessionId != 0));
        var (cars, info) = (evening.Reader.Picture!.Frame, evening.Reader.Picture.Info);
        Assert.True(cars.CarCount > 5 && cars.PlayerIndex == evening.Truth.PlayerIndex && cars.Player.InReplay && info.Drivers.Count > 5);
        Assert.True(cars.SessionId == info.SessionId && info.SessionId != id && info.SessionId != evening.Frame.SessionId);
        evening.Reader.Close();
        Assert.Equal((ReplayMoment.None, null), (evening.Reader.Replay, evening.Reader.Picture));
    }

    [Theory]
    [InlineData("irsdkEnableMem=0                      ; Enable memory telemetry", true)]
    [InlineData("irsdkEnableMem=1                      ; Enable memory telemetry", false)]
    [InlineData("irsdkEnableMem = 0", true)]
    [InlineData("; irsdkEnableMem=0", false)]
    public void Telemetry_that_is_switched_off_is_explained(string line, bool isOff)
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, $"[Misc]\r\nautoResetPitBox=1\r\n{line}\r\nirsdkEnableDisk=1\r\nirsdkLogSetup=0\r\n");
            // iRacing writes the file when it starts, which is when we look.
            using (new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
            {
                var reader = new IRacingReader(new FakeIRacing { Exists = false }, NoCars.Instance, RunAtOnce.Instance, file);
                Assert.Equal(ReadResult.NoGame, reader.Read(new Frame()));
                Assert.Equal(isOff, reader.Problem is not null);
                if (isOff) Assert.Contains("change irsdkEnableMem to 1", reader.Problem);
                Assert.Null(AppIni.WhyNoFiles(file));
                Assert.Contains("change irsdkLogSetup to 1", AppIni.WhyNoSetup(file));
            }
            Assert.StartsWith("[Misc]", File.ReadAllText(file));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
