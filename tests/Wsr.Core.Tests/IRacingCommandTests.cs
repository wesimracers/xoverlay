using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The two things this app may ever tell a game: what to do at the next stop, and its own telemetry file on or off.</summary>
public sealed class IRacingCommandTests : WithFolder
{
    private const PitService AllFour = PitService.AllTyres;

    /// <summary>Driving in the middle of a race.</summary>
    private static IRacingEvening Racing()
    {
        var evening = new IRacingEvening().StartAt(100);
        evening.Game.PitFuel = 30;
        // Six seconds after the start of a session the race state begins to work.
        evening.Until(107, 0.1);
        return evening;
    }

    private static Task<PitOrderResult> Order(IRacingEvening evening, float? litres, PitService? services = null, int? tyre = null, Action? beforeEachLook = null, PitService about = PitDialog.Everything) => new PitDialog(litres, services, tyre, () =>
    {
        beforeEachLook?.Invoke();
        return Task.FromResult(PitState.Of(evening.Race));
    }, evening.Game.Receive, () =>
    {
        evening.Step();
        return Task.CompletedTask;
    }, about).RunAsync(default);

    [Fact]
    public async Task An_order_is_done_when_the_game_shows_it()
    {
        var evening = Racing();
        Assert.Equal(PitOrderResult.Done, await Order(evening, 44.2f, AllFour | PitService.Fuel | PitService.FastRepair, 1));
        Assert.Equal((0x5Fu, 45f, 1), (evening.Game.PitServices, evening.Game.PitFuel, evening.Game.PitTyre));
        Assert.Equal((45f, AllFour | PitService.Fuel | PitService.FastRepair), (evening.Frame.Player.PitFuelRequest, evening.Frame.Player.PitRequest));
        // The numbers of the official interface: compound, four wheels, fast repair, 45 litres.
        Assert.Equal([0x000C0009u, 0x00030009, 0x00040009, 0x00050009, 0x00060009, 0x00080009, 0x00020009], evening.Game.Received.Select(message => message.Command));
        Assert.Equal([1, 0, 0, 0, 0, 0, 45], evening.Game.Received.Select(message => message.Amount));
    }

    [Fact]
    public async Task Only_what_is_different_is_sent()
    {
        var evening = Racing();
        (evening.Game.PitServices, evening.Game.PitFuel) = (0x3F, 45.4f);
        evening.Wait(3);
        Assert.Equal(PitOrderResult.Done, await Order(evening, 45, AllFour | PitService.Fuel | PitService.Windscreen));
        Assert.Empty(evening.Game.Received);
        Assert.Equal(PitOrderResult.Done, await Order(evening, null, PitService.LeftFront | PitService.LeftRear | PitService.Fuel));
        // Single wheels cannot be switched off: all go off, two come back.
        Assert.Equal([0x00070009u, 0x00030009, 0x00050009, 0x00090009], evening.Game.Received.Select(message => message.Command));
        Assert.Equal((0x15u, 45.4f), (evening.Game.PitServices, evening.Game.PitFuel));
        Assert.Equal(PitOrderResult.Done, await Order(evening, null));
        Assert.Equal(4, evening.Game.Received.Count);
    }

    [Theory]
    [InlineData(1, 37, 37)]
    [InlineData(1, 36.2, 37)]
    [InlineData(1, 36.02, 36)]
    [InlineData(3.785, 40, 41.635)]
    [InlineData(3.785, 44, 45.42)]
    public async Task Fuel_is_never_less_than_ordered(float step, float order, float result)
    {
        var evening = Racing();
        evening.Game.FuelStep = step;
        Assert.Equal(PitOrderResult.Done, await Order(evening, order));
        Assert.Equal(result, evening.Game.PitFuel, 0.01f);
        Assert.Equal(0x10u, evening.Game.PitServices);
    }

    [Fact]
    public async Task No_fuel_has_a_message_of_its_own()
    {
        var evening = Racing();
        evening.Game.PitServices = 0x1F;
        evening.Wait(3);
        Assert.Equal(PitOrderResult.Done, await Order(evening, 0));
        // An amount of 0 would have meant "as much as before".
        Assert.Equal(new GameMessage(0x000B0009, 0), Assert.Single(evening.Game.Received));
        Assert.Equal(0x0Fu, evening.Game.PitServices);
        Assert.Equal(PitOrderResult.Done, await Order(evening, null, AllFour | PitService.Fuel));
        Assert.Equal((0x1Fu, 30f), (evening.Game.PitServices, evening.Game.PitFuel));
    }

    [Fact]
    public async Task Nothing_is_sent_when_it_could_do_harm()
    {
        var evening = Racing();
        // Out of the car, while the crew works, and in the box of a race before or after the work.
        evening.Wait(3, truth => truth.Player.Driving = false);
        Assert.Equal(PitOrderResult.NotNow, await Order(evening, 40, AllFour));
        evening.Wait(3, truth => truth.Player.PitServiceActive = true);
        Assert.Equal(PitOrderResult.NotNow, await Order(evening, 40, AllFour));
        evening.Wait(3, truth => truth.Player.InPitStall = true);
        Assert.Equal(PitOrderResult.NotNow, await Order(evening, 40, AllFour));
        evening.Race.GoSilent();
        Assert.Equal(PitOrderResult.NotNow, await Order(evening, 40, AllFour));
        Assert.Empty(evening.Game.Received);
    }

    [Fact]
    public async Task An_order_stops_in_the_middle_when_the_crew_begins()
    {
        var evening = Racing();
        var looks = 0;
        Assert.Equal(PitOrderResult.NotNow, await Order(evening, 40, AllFour, beforeEachLook: () =>
        {
            if (looks++ == 5) evening.Wait(2, truth => truth.Player.PitServiceActive = true);
        }));
        Assert.InRange(evening.Game.Received.Count, 1, 3);
    }

    [Fact]
    public async Task A_game_that_does_not_listen_is_reported_after_two_tries()
    {
        var evening = Racing();
        evening.Game.IsDeaf = true;
        Assert.Equal(PitOrderResult.NotAccepted, await Order(evening, 40, AllFour));
        Assert.Equal(2, evening.Game.Received.Count);
        Assert.InRange(evening.Truth.SessionTime, 107, 109);
    }

    /// <summary>Which wheels a car can change one by one nobody tells us: it shows with the first message, and then everything is as it was.</summary>
    [Theory]
    [InlineData(true, PitService.LeftFront, 0x0u)]
    [InlineData(true, PitService.LeftFront | PitService.LeftRear, 0xFu)]
    [InlineData(false, PitService.LeftFront | PitService.RightFront, 0x0u)]
    [InlineData(false, PitService.RightRear, 0xFu)]
    [InlineData(false, PitService.LeftFront, 0x5u)]
    public async Task Tyres_that_the_car_cannot_change_alone_leave_the_others_as_they_were(bool isOneSwitch, PitService ordered, uint before)
    {
        var evening = Racing();
        (evening.Game.ChangesAllTyres, evening.Game.ChangesSides, evening.Game.PitServices) = (isOneSwitch, !isOneSwitch, before | 0x30);
        evening.Wait(3);
        Assert.Equal(PitOrderResult.NotThoseTyres, await Order(evening, 45, ordered, about: AllFour));
        // Neither the tyres nor the fuel behind them.
        Assert.Equal((before | 0x30, 30f), (evening.Game.PitServices, evening.Game.PitFuel));
        Assert.InRange(evening.Game.Received.Count, 2, 5);
        Assert.Equal(PitOrderResult.Done, await Order(evening, null, AllFour, about: AllFour));
        if (!isOneSwitch) Assert.Equal(PitOrderResult.Done, await Order(evening, null, PitService.LeftFront | PitService.LeftRear, about: AllFour));
    }

    /// <summary>"Clean the windscreen" says nothing about fuel and tyres, and by the time he says yes they may be others than when he ordered it.</summary>
    [Fact]
    public async Task What_the_order_is_not_about_stays_as_the_game_has_it()
    {
        var evening = Racing();
        evening.Game.PitServices = 0x5F;
        evening.Wait(3);
        Assert.Equal(PitOrderResult.Done, await Order(evening, null, PitService.Windscreen, about: PitService.Windscreen));
        Assert.Equal((0x7Fu, 30f), (evening.Game.PitServices, evening.Game.PitFuel));
        Assert.Equal(PitOrderResult.Done, await Order(evening, 20, PitService.LeftFront | PitService.LeftRear, about: AllFour));
        Assert.Equal((0x75u, 20f), (evening.Game.PitServices, evening.Game.PitFuel));
        Assert.Equal(PitOrderResult.Done, await Order(evening, 0, PitService.None, about: PitDialog.Everything));
        Assert.Equal(0u, evening.Game.PitServices);
    }

    [Fact]
    public async Task Automatic_fuel_that_overwrites_the_order_is_noticed()
    {
        var evening = Racing();
        evening.Game.AutoFuel = 61;
        evening.Wait(60);
        Assert.True(evening.Frame.Player.PitRequest.HasFlag(PitService.AutoFuel));
        Assert.Equal(PitOrderResult.NotAccepted, await Order(evening, 40));
        Assert.Equal(PitOrderResult.Done, await Order(evening, 60.5f));
        Assert.Equal(PitOrderResult.Done, await Order(evening, null, AllFour | PitService.Fuel));
    }

    // ---- the telemetry file ----

    [Fact]
    public void A_file_is_written_for_every_drive_the_driver_wants_recorded()
    {
        var files = new FileSwitch();
        Assert.Null(files.Next(RecordWhen.TestingAndPractice, null));
        Assert.Null(files.Next(RecordWhen.TestingAndPractice, Drive(SessionKind.Practice, isDriving: false)));
        Assert.True(Twice(files, RecordWhen.TestingAndPractice, Drive(SessionKind.Practice)));
        Assert.Null(files.Next(RecordWhen.TestingAndPractice, Drive(SessionKind.Practice, file: TelemetryFile.Writing)));
        Assert.True(files.IsOurs);
        Assert.Null(files.Next(RecordWhen.TestingAndPractice, Drive(SessionKind.Practice, isDriving: false, TelemetryFile.Armed)));
        // iRacing goes on by itself with the next drive, until the race begins.
        Assert.Null(files.Next(RecordWhen.TestingAndPractice, Drive(SessionKind.Practice, file: TelemetryFile.Writing)));
        Assert.False(files.Next(RecordWhen.TestingAndPractice, Drive(SessionKind.Race, isDriving: false, TelemetryFile.Armed)));
        Assert.Null(Twice(files, RecordWhen.TestingAndPractice, Drive(SessionKind.Race)));
        Assert.True(Twice(new FileSwitch(), RecordWhen.Always, Drive(SessionKind.Race)));
        Assert.Null(Twice(new FileSwitch(), RecordWhen.Never, Drive(SessionKind.Practice)));
    }

    [Fact]
    public void A_file_that_somebody_else_began_is_not_touched()
    {
        var files = new FileSwitch();
        // iRacing begins it a moment after the driver got in.
        Assert.Null(files.Next(RecordWhen.TestingAndPractice, Drive(SessionKind.Practice)));
        Assert.Null(files.Next(RecordWhen.TestingAndPractice, Drive(SessionKind.Practice, file: TelemetryFile.Writing)));
        Assert.False(files.IsOurs);
        Assert.Null(files.Next(RecordWhen.TestingAndPractice, Drive(SessionKind.Race, file: TelemetryFile.Writing)));
        Assert.Null(files.Next(RecordWhen.Never, Drive(SessionKind.Race, file: TelemetryFile.Writing)));
    }

    [Fact]
    public void A_file_the_driver_stops_stays_off_until_he_gets_in_again()
    {
        var files = new FileSwitch();
        var writing = Drive(SessionKind.Practice, file: TelemetryFile.Writing);
        Assert.True(Twice(files, RecordWhen.Always, Drive(SessionKind.Practice)));
        Assert.Null(files.Next(RecordWhen.Always, writing));
        Assert.True(files.Press(start: false, writing));
        for (var i = 0; i < 10; i++) Assert.Null(files.Next(RecordWhen.Always, Drive(SessionKind.Practice)));
        Assert.False(files.WasRefused || files.IsOurs);
        files.Next(RecordWhen.Always, Drive(SessionKind.Practice, isDriving: false));
        Assert.True(Twice(files, RecordWhen.Always, Drive(SessionKind.Practice)));
        // The same when he stops it in the game itself.
        Assert.Null(files.Next(RecordWhen.Always, writing));
        for (var i = 0; i < 10; i++) Assert.Null(files.Next(RecordWhen.Always, Drive(SessionKind.Practice)));
        Assert.False(files.WasRefused);
    }

    [Fact]
    public void The_button_counts_for_one_drive()
    {
        var files = new FileSwitch();
        Assert.False(files.Press(start: true, Drive(SessionKind.Race, isDriving: false)));
        Assert.Null(files.Next(RecordWhen.Ask, Drive(SessionKind.Race, isDriving: false)));
        Assert.True(Twice(files, RecordWhen.Ask, Drive(SessionKind.Race)));
        Assert.Null(files.Next(RecordWhen.Ask, Drive(SessionKind.Race, file: TelemetryFile.Writing)));
        Assert.False(files.Next(RecordWhen.Ask, Drive(SessionKind.Race, isDriving: false, TelemetryFile.Armed)));
        Assert.Null(Twice(files, RecordWhen.Ask, Drive(SessionKind.Race)));
    }

    [Fact]
    public void A_game_that_writes_nothing_is_noticed()
    {
        var files = new FileSwitch();
        Assert.True(Twice(files, RecordWhen.Always, Drive(SessionKind.Practice)));
        Assert.False(files.WasRefused);
        for (var i = 0; i < 4; i++) Assert.Null(files.Next(RecordWhen.Always, Drive(SessionKind.Practice)));
        Assert.True(files.WasRefused);
        files.Next(RecordWhen.Always, null);
        Assert.False(files.WasRefused);
    }

    [Fact]
    public void The_reader_and_the_game_agree_about_the_file()
    {
        var evening = new IRacingEvening().StartAt(100);
        Assert.Equal(new DriveState(SessionKind.Race, true, TelemetryFile.Off), evening.Reader.Drive);
        evening.Game.Receive(GameMessage.ForFile(on: true));
        Assert.Equal(new GameMessage(0x0001000A, 0), evening.Game.Received[0]);
        evening.Wait(4);
        Assert.Equal(new DriveState(SessionKind.Race, true, TelemetryFile.Writing), evening.Reader.Drive);
        evening.Wait(4, truth => truth.Player.Driving = false);
        Assert.Equal(new DriveState(SessionKind.Race, false, TelemetryFile.Armed), evening.Reader.Drive);
        evening.Game.Receive(GameMessage.ForFile(on: false));
        Assert.Equal(new GameMessage(0x0000000A, 0), evening.Game.Received[1]);
    }

    [Fact]
    public void Only_our_own_old_files_are_deleted()
    {
        var list = Path.Combine(_folder, "own.txt");
        var telemetry = Directory.CreateDirectory(Path.Combine(_folder, "telemetry")).FullName;
        var own = new OwnFiles(telemetry, list);
        own.Note(DateTime.UtcNow);
        Write("driver.ibt", daysOld: 30);
        own.Note(DateTime.UtcNow.AddMinutes(-1));       // the newest file is an old one: iRacing has begun none
        Write("a.ibt", daysOld: 0);
        own.Note(DateTime.UtcNow.AddMinutes(-1));
        own.Note(DateTime.UtcNow.AddMinutes(-1));
        File.SetLastWriteTimeUtc(Path.Combine(telemetry, "a.ibt"), DateTime.UtcNow.AddDays(-9));
        Write("b.ibt", daysOld: 0);
        own.Note(DateTime.UtcNow.AddMinutes(-1));
        own.DeleteOld(0);
        Assert.Equal(["a.ibt", "b.ibt", "driver.ibt"], Names());
        own.DeleteOld(7);
        Assert.Equal(["b.ibt", "driver.ibt"], Names());
        // A list that somebody has changed never reaches outside the folder.
        File.WriteAllText(Path.Combine(_folder, "precious.ibt"), "");
        File.SetLastWriteTimeUtc(Path.Combine(_folder, "precious.ibt"), DateTime.UtcNow.AddDays(-90));
        File.WriteAllText(list, "../precious.ibt\ndriver.txt\n\n");
        new OwnFiles(telemetry, list).DeleteOld(1);
        Assert.True(File.Exists(Path.Combine(_folder, "precious.ibt")));

        void Write(string name, int daysOld)
        {
            File.WriteAllText(Path.Combine(telemetry, name), "x");
            File.SetLastWriteTimeUtc(Path.Combine(telemetry, name), DateTime.UtcNow.AddDays(-daysOld));
        }

        string[] Names() => [.. Directory.GetFiles(telemetry).Select(file => Path.GetFileName(file)).Order()];
    }

    /// <summary>Two looks, a second apart: the first never does anything.</summary>
    private static bool? Twice(FileSwitch files, RecordWhen when, DriveState drive)
    {
        Assert.Null(files.Next(when, drive));
        return files.Next(when, drive);
    }

    private static DriveState Drive(SessionKind kind, bool isDriving = true, TelemetryFile file = TelemetryFile.Off) => new(kind, isDriving, file);
}
