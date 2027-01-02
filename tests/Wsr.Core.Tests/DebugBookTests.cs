using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Wsr.Core.Demo;
using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Games;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>What "Debug" keeps: complete enough to play it again, readable for a stranger, never more than the driver allows, and nothing at all while it is off.</summary>
public sealed class DebugBookTests : WithFolder
{
    private const long Gigabyte = 1L << 30;
    private readonly FakeTime _clock = new();
    private long _free = 100 * Gigabyte;

    private string Root => Path.Combine(_folder, "debug");

    private DebugBook Book(IWorker? worker = null) => new(Root, worker ?? new OneAtATime(), _clock) { Free = _ => _free };

    private string[] Folders => Directory.Exists(Root) ? [.. Directory.GetDirectories(Root).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)] : [];

    private string OnlyFolder => Path.Combine(Root, Assert.Single(Folders));

    private static string[] Looks(string folder) => [.. Directory.GetFiles(folder, "*.look").Order(StringComparer.Ordinal)];

    private static IReadOnlyList<ShownText> Screen(string text) => [new("relative", new Box(0, 0, 40, 20), text), new("relative", new Box(60, 0, 40, 20), "+1.2"), new("fuel", new Box(0, 0, 40, 20), "FUEL")];

    /// <summary>A race in iRacing with the book beside it, as the app keeps it: the memory after every look, the race after every picture.</summary>
    private IRacingEvening Drive(DebugBook book, IRacingEvening evening, double seconds, double step = 1 / 60.0, Func<IReadOnlyList<ShownText>>? shown = null, Action? each = null)
    {
        for (var end = evening.Simulator.Time + seconds; evening.Simulator.Time < end;)
        {
            var result = evening.Step(step);
            _clock.Advance(step);
            book.Look(evening.Reader, result == ReadResult.Fresh);
            if (result != ReadResult.Fresh) continue;
            book.Follow(evening.Race, shown ?? (static () => []));
            each?.Invoke();
        }
        return evening;
    }

    /// <summary>The game closes, and then he switches it off.</summary>
    private static void End(DebugBook book)
    {
        book.Look(null, hasNews: false);
        book.Set(false, 5000);
    }

    // ---- what the game handed out ----

    [Fact]
    public void What_iRacing_handed_out_can_be_played_again_and_gives_the_same_race()
    {
        var (book, evening, seen) = (Book(), new IRacingEvening(), new Dictionary<double, (float, float, int)>());
        book.Set(true, 5000);
        Drive(book, evening, 40, each: () =>
        {
            seen[evening.Frame.SessionTime] = Of(evening.Frame);
            // The results change in the middle of the race, and with them the length of the text.
            if (seen.Count is 700 or 1400) evening.Game.WriteText(evening.Text(results: seen.Count == 1400));
        });
        End(book);

        var file = Assert.Single(Looks(OnlyFolder));
        Assert.Equal("game-180000.look", Path.GetFileName(file));
        using var played = new LookStage(file, NoCars.Instance);
        var (frame, looks, news) = (new Frame(), 0, 0);
        for (; played.Next(); looks++)
        {
            if (played.Reader.Read(frame) != ReadResult.Fresh) continue;
            news++;
            Assert.Equal(seen[frame.SessionTime], Of(frame));
        }
        // Every third row, and nothing is lost but the first ones, which our reader does not trust.
        Assert.InRange(looks, 760, 800);
        Assert.InRange(news, looks - 10, looks);
        Assert.Equal(evening.Reader.Info.Drivers.Select(driver => driver?.Name), played.Reader.Info.Drivers.Select(driver => driver?.Name));

        static (float, float, int) Of(Frame frame) => (frame.PlayerCar.LapFraction, frame.Cars[7].LapFraction, frame.Cars[7].Position);
    }

    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void The_same_for_the_other_games(Sim sim)
    {
        var (book, game, race, truth) = (Book(), new FakeGame(sim) { Track = "Mills Metropark" }, new RaceSimulator(DemoScript.Dry with { Sim = sim, Field = [(DemoScript.Gt3, 6)], Player = 0 }), new Frame());
        book.Set(true, 5000);
        for (var row = 0; row < 600; row++)
        {
            game.Follow(race, 1 / 20.0, truth, timing: row % 4 == 0);
            _clock.Advance(1 / 20.0);
            book.Look(game.Reader, game.Reader.Read(game.Frame) == ReadResult.Fresh);
        }
        End(book);

        // No race state has told the book of a session, and the memory was worth keeping all the same.
        Assert.EndsWith(sim == Sim.RFactor2 ? "_rfactor-2" : "_le-mans-ultimate", OnlyFolder, StringComparison.Ordinal);
        using var played = new LookStage(Assert.Single(Looks(OnlyFolder)), NoCars.Instance);
        var (frame, news) = (new Frame(), 0);
        while (played.Next())
            if (played.Reader.Read(frame) == ReadResult.Fresh) news++;
        Assert.InRange(news, 35, 45);
        Assert.Equal((sim, game.Reader.Info.Track.Name, 6), (played.Reader.Sim, played.Reader.Info.Track.Name, frame.CarCount));
        Assert.Equal(game.Frame.SessionTime, frame.SessionTime, 0.6);
    }

    /// <summary>LMU writes what people say to each other between its contacts and penalties, and what is not covered by a new text stays there.</summary>
    [Fact]
    public void Of_the_chat_in_the_memory_of_LMU_nothing_is_kept_and_the_contacts_around_it_are()
    {
        var (book, game, race, truth) = (Book(), new FakeGame(Sim.LeMansUltimate) { Track = "Mills Metropark" }, new RaceSimulator(DemoScript.Dry with { Sim = Sim.LeMansUltimate, Field = [(DemoScript.Gt3, 6)], Player = 0 }), new Frame());
        book.Set(true, 5000);
        for (var row = 0; row < 600; row++)
        {
            var hit = $"<Incident et=\"{row / 20.0}\">{game.Cars.FirstOrDefault()?.Driver}(90) reported contact (1250.40) with Immovable</Incident>\n";
            game.Text = (row / 20 % 4) switch
            {
                0 => $"{hit}<ChatMessage et=\"{row / 20.0}\">Somebody: whisper {new string('x', row / 2)} whisper</ChatMessage>\n{hit}", 1 => hit, 2 => $"whisper</ChatMessage>\n{hit}<ChatMessage et=\"1\">Somebody: whis", _ => "",
            };
            game.Follow(race, 1 / 20.0, truth, timing: row % 4 == 0);
            _clock.Advance(1 / 20.0);
            book.Look(game.Reader, game.Reader.Read(game.Frame) == ReadResult.Fresh);
        }
        End(book);
        var file = Assert.Single(Looks(OnlyFolder));
        var memory = Encoding.Latin1.GetString(Unpacked(file));
        Assert.DoesNotContain("whis", memory, StringComparison.Ordinal);
        Assert.DoesNotContain("Somebody", memory, StringComparison.Ordinal);
        using var played = new LookStage(file, NoCars.Instance);
        var (frame, contacts) = (new Frame(), 0);
        while (played.Next())
            if (played.Reader.Read(frame) == ReadResult.Fresh) contacts += frame.ReportCount;
        Assert.True(contacts > 5, $"{contacts} contacts");
    }

    /// <summary>Every line stands in the memory for one update, a fifth of a second, and the book looks twice a second: of five lines it would have three never seen.</summary>
    [Fact]
    public void Every_contact_that_LMU_has_told_is_in_the_file()
    {
        var (book, game, race, truth) = (Book(), new FakeGame(Sim.LeMansUltimate) { Track = "Mills Metropark" }, new RaceSimulator(DemoScript.Dry with { Sim = Sim.LeMansUltimate, Field = [(DemoScript.Gt3, 6)], Player = 0 }), new Frame());
        book.Set(true, 5000);
        var (told, kept) = (new List<int>(), new List<int>());
        for (var update = 0; update < 1000; update++)
        {
            // The file begins when the book has waited for the name of the session.
            var car = update > 60 && update % 7 is 0 or 1 ? game.Cars[update % 6] : null;
            game.Text = car is null ? "" : $"<Incident et=\"{update * 2}\">{car.Driver}({car.Slot}) reported contact (1250.40) with Immovable</Incident>\n";
            for (var row = 0; row < 4; row++)
            {
                game.Follow(race, 1 / 20.0, truth, timing: row == 0);
                _clock.Advance(1 / 20.0);
                var result = game.Reader.Read(game.Frame);
                if (result == ReadResult.Fresh) told.AddRange(Contacts(game.Frame));
                book.Look(game.Reader, result == ReadResult.Fresh);
            }
        }
        End(book);
        using var played = new LookStage(Assert.Single(Looks(OnlyFolder)), NoCars.Instance);
        var frame = new Frame();
        while (played.Next())
            if (played.Reader.Read(frame) == ReadResult.Fresh) kept.AddRange(Contacts(frame));
        Assert.True(told.Count > 250, $"{told.Count} contacts");
        Assert.Equal(told, kept);

        static IEnumerable<int> Contacts(Frame frame) => frame.Reports.Take(frame.ReportCount).Select(report => report.Car).ToArray();
    }

    [Theory]
    [InlineData("<Score a>x</Score>\n<ChatMessage et=\"1\">A: b</ChatMessage>\n<Sector>y</Sector>\n", "<Score a>x</Score>\n?\n<Sector>y</Sector>\n")]
    [InlineData("<Score a>x</Score>\n<Chat>A: 1 > 2</Chat>", "<Score a>x</Score>\n?")]
    [InlineData("<Score a>x</Score>\n<ChatMessage et=\"1\">cut off he", "<Score a>x</Score>\n?")]
    [InlineData("rest of it</ChatMessage>\n<Score a>x</Score>\n", "?\n<Score a>x</Score>\n")]
    [InlineData("<Score a>x</Score>\0left over</ChatMessage>\n\0\0", "<Score a>x</Score>\0?\n\0\0")]
    [InlineData("\0\u0003\0Chatterley\0<Incident>Chatterley(1) hit</Incident>\n", "\0\u0003\0Chatterley\0<Incident>Chatterley(1) hit</Incident>\n")]
    public void A_line_of_the_chat_goes_as_a_whole_and_nothing_else_does(string memory, string left)
    {
        var bytes = Encoding.UTF8.GetBytes(memory);
        GameLook.LeaveOutChat(bytes);
        Assert.Equal(memory.Length, bytes.Length);
        Assert.Equal(left, System.Text.RegularExpressions.Regex.Replace(Encoding.UTF8.GetString(bytes), " {3,}", "?"));
    }

    private static byte[] Unpacked(string file)
    {
        using var zip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        using var all = new MemoryStream();
        zip.CopyTo(all);
        return all.ToArray();
    }

    /// <summary>The first look at the memory of this game is larger than what is handed over at once, and who drives where is told a moment after the first numbers.</summary>
    [Fact]
    public void The_first_numbers_of_a_session_wait_for_its_folder()
    {
        var (book, game, race, truth) = (Book(), new FakeGame(Sim.LeMansUltimate) { Track = "Mills Metropark" }, new RaceSimulator(DemoScript.Dry with { Sim = Sim.LeMansUltimate, Field = [(DemoScript.Gt3, 6)], Player = 0 }), new Frame());
        var state = new RaceState(NoKnowledge.Instance);
        book.Set(true, 5000);
        for (var row = 0; row < 100; row++)
        {
            game.Follow(race, 1 / 20.0, truth, timing: row % 4 == 0);
            _clock.Advance(1 / 20.0);
            var result = game.Reader.Read(game.Frame);
            book.Look(game.Reader, result == ReadResult.Fresh);
            if (result != ReadResult.Fresh) continue;
            state.Update(game.Frame, row < 30 ? RaceInfo.Empty : game.Reader.Info);
            book.Follow(state, static () => []);
        }
        End(book);
        Assert.EndsWith("_race", OnlyFolder, StringComparison.Ordinal);
        Assert.Single(Looks(OnlyFolder));
    }

    /// <summary>An update of the game has changed its memory: this is when it is worth most to have it.</summary>
    [Fact]
    public void What_our_reader_does_not_understand_is_kept_too()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        var game = new Riddle(evening.Reader);
        book.Set(true, 5000);
        // The app looks for a game every two seconds.
        for (var look = 0; look < 40; look++)
        {
            evening.Step(2);
            _clock.Advance(2);
            // In its menu it gives nothing either, and that is no riddle.
            game.Problem = look < 10 ? null : "This version of the game is not known.";
            book.Look(game, hasNews: false);
            if (look == 9) Assert.Empty(Folders);
        }
        End(book);
        Assert.EndsWith("_iracing", OnlyFolder, StringComparison.Ordinal);
        var file = Assert.Single(Looks(OnlyFolder));
        // It waits a moment for the facts of a session, and these do not come.
        Assert.Equal("game-180034.look", Path.GetFileName(file));
        Assert.InRange(LooksIn(file), 20, 30);
    }

    /// <summary>Its memory is there, and our reader makes nothing of it.</summary>
    private sealed class Riddle(IGameReader game) : IGameReader
    {
        public Sim Sim => game.Sim;
        public IReadOnlyList<string> ProcessNames => game.ProcessNames;
        public nint NewsEvent => 0;
        public RaceInfo Info => RaceInfo.Empty;
        public IReadOnlyList<(string Name, IGameMemory Memory)> Blocks => game.Blocks;
        public string? Problem { get; set; }
        public ReadResult Read(Frame frame) => ReadResult.NoGame;

        public void Close()
        {
        }

        public void Dispose()
        {
        }
    }

    /// <summary>The app falls over, or the PC loses its power in the middle of a write.</summary>
    [Fact]
    public void A_file_that_breaks_off_can_be_read_up_to_there()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        book.Set(true, 5000);
        Drive(book, evening, 40);
        var file = Assert.Single(Looks(OnlyFolder));
        var whole = LooksIn(file);
        book.Set(false, 5000);
        var broken = Path.Combine(_folder, "broken.look");
        var bytes = File.ReadAllBytes(file);
        File.WriteAllBytes(broken, bytes[..(bytes.Length - 5000)]);
        // What the race thread still had in its hands is missing too, a few seconds at most.
        Assert.InRange(whole, 640, 800);
        Assert.InRange(LooksIn(broken), whole / 2, whole);
    }

    private static int LooksIn(string file)
    {
        using var game = new LookStage(file, NoCars.Instance);
        var looks = 0;
        while (game.Next()) looks++;
        return looks;
    }

    [Fact]
    public void When_the_disk_hangs_the_race_goes_on_and_afterwards_the_file_is_right_again()
    {
        var (disk, evening) = (new Later(), new IRacingEvening());
        var book = Book(disk);
        book.Set(true, 5000);
        disk.Finish();
        Drive(book, evening, 20);
        disk.Finish();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var second = 0; second < 90; second++) Drive(book, evening, 1);
        Assert.InRange(disk.Count, 1, 60);
        disk.Finish();
        Drive(book, evening, 20);
        book.Set(false, 5000);
        disk.Finish();

        using var played = new LookStage(Assert.Single(Looks(OnlyFolder)), NoCars.Instance);
        var (frame, last, longest) = (new Frame(), 0.0, 0.0);
        while (played.Next())
        {
            if (played.Reader.Read(frame) != ReadResult.Fresh) continue;
            if (last > 0) longest = Math.Max(longest, frame.SessionTime - last);
            last = frame.SessionTime;
        }
        // Some time is missing, and what comes after it is as good as before.
        Assert.InRange(longest, 5, 91);
        Assert.InRange(last, evening.Frame.SessionTime - 6, evening.Frame.SessionTime);
        Assert.Equal(evening.Reader.Info.Drivers.Count(driver => driver is not null), played.Reader.Info.Drivers.Count(driver => driver is not null));
    }

    // ---- the folders ----

    [Fact]
    public void Every_session_has_a_folder_that_says_what_it_is()
    {
        var (evening, screen) = (new IRacingEvening(), "qualifying");
        var book = new DebugBook(Root, new OneAtATime(), _clock) { Free = _ => _free, Version = "1.3.4.2+3f2a1bc", Engineer = () => $"Engineer: Normal, and it is {screen}." };
        // The overlays are painted after the book has seen a picture: what stands on the screen is that of the one before.
        void Paint() => screen = evening.Frame.SessionIndex == 1 ? "the race" : "qualifying";
        book.Set(true, 5000);
        Drive(book, evening, 12.5, shown: () => Screen(screen), each: Paint);
        book.Say("YOU", "How is my fuel?", "question fuel, voice/001_180012.wav");
        book.Say("HE", "Fuel for\ntwelve laps.");
        GoToTheRace(evening);
        Drive(book, evening, 15, shown: () => Screen(screen), each: Paint);
        End(book);

        Assert.Equal(2, Folders.Length);
        Assert.All(Folders, name => Assert.Matches("^261224-1[89]\\d{4}_demo-park-full_demo-prototype_race$", name));
        var (first, second) = (Path.Combine(Root, Folders[0]), Path.Combine(Root, Folders[1]));
        Assert.Contains("iRacing 2026.12.16.02, Demo Park Full, Demo Prototype, Race", File.ReadAllText(Path.Combine(first, "read-me.txt")), StringComparison.Ordinal);
        Assert.StartsWith("wesimracers 1.3.4.2+3f2a1bc has written this from 24 December 2026, 18:00:00 on", File.ReadAllText(Path.Combine(first, "read-me.txt")), StringComparison.Ordinal);
        Assert.Contains("Engineer: Normal, and it is qualifying.", File.ReadAllLines(Path.Combine(first, "read-me.txt")));
        Assert.Equal(["18:00:12  lap 0    YOU        How is my fuel?  [question fuel, voice/001_180012.wav]", "18:00:12  lap 0    HE         Fuel for / twelve laps."], File.ReadAllLines(Path.Combine(first, "talk.txt")));
        Assert.Equal(["18:00:01", "[relative]", "  qualifying | +1.2", "[fuel]", "  FUEL", ""], File.ReadAllLines(Path.Combine(first, "overlays.txt")));
        Assert.Equal(["[relative]", "  the race | +1.2", "[fuel]", "  FUEL", ""], File.ReadAllLines(Path.Combine(second, "overlays.txt"))[1..]);
        Assert.True(Looks(first).Length == 1 && Looks(second).Length == 1);
        Assert.InRange(LooksIn(Looks(second)[0]), 200, 320);
    }

    /// <summary>Qualifying is over, the race begins.</summary>
    private static void GoToTheRace(IRacingEvening evening)
    {
        evening.Info = evening.Info with { Sessions = [evening.Info.Sessions[0] with { Index = 0, Kind = SessionKind.Qualifying }, evening.Info.Sessions[0] with { Index = 1 }] };
        evening.Also = game =>
        {
            game.Set("SessionNum", 1);
            game.Set("SessionUniqueID", 2);
        };
        evening.Game.WriteText(evening.Text(session: 1));
    }

    [Fact]
    public void What_has_not_changed_is_not_written_again()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        book.Set(true, 5000);
        Drive(book, evening, 60, 0.1, shown: () => Screen("12"));
        book.Set(false, 5000);
        Assert.Single(File.ReadAllLines(Path.Combine(OnlyFolder, "overlays.txt")), line => line.Length == 8 && line[2] == ':');
    }

    /// <summary>The clock on one of them changes all the time, but in a list without it nobody could tell "they were gone" from "nothing has changed".</summary>
    [Fact]
    public void When_the_overlays_go_away_that_is_there_too()
    {
        var (book, evening, isThere) = (Book(), new IRacingEvening(), false);
        book.Set(true, 5000);
        for (var part = 0; part < 4; part++, isThere = !isThere) Drive(book, evening, 11, 0.1, shown: () => isThere ? Screen("12") : []);
        book.Set(false, 5000);
        Assert.Equal(["[relative]", "(no overlay was to be seen)", "[relative]"], File.ReadAllLines(Path.Combine(OnlyFolder, "overlays.txt")).Where(line => line.StartsWith("[rel", StringComparison.Ordinal) || line.StartsWith('(')));
    }

    /// <summary>The overlays follow the picture, and the game does not say which session it shows.</summary>
    [Fact]
    public void Beside_a_saved_replay_the_texts_on_the_screen_are_kept_too()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        book.Set(true, 5000);
        Replay(400, 0.05);
        Assert.EndsWith("_iracing", OnlyFolder, StringComparison.Ordinal);
        Assert.Equal(["18:00:10", "18:00:15"], TimesIn(OnlyFolder));

        // He has driven, and watches one again for longer than anybody would still talk about his race.
        Drive(book, evening, 5);
        Replay(1000, 1);
        End(book);
        Assert.Equal(["iracing", "race", "iracing"], Folders.Select(name => name[(name.LastIndexOf('_') + 1)..]));
        Assert.InRange(TimesIn(Path.Combine(Root, Folders[2])).Length, 60, 90);

        void Replay(int rows, double step)
        {
            var (race, frame) = (new RaceState(NoKnowledge.Instance), new Frame());
            for (var row = 0; row < rows; row++)
            {
                evening.Step(step);
                _clock.Advance(step);
                (frame.SessionTime, frame.Clock) = (row, evening.Race.Now);
                race.Update(frame, RaceInfo.Empty);
                book.Look(evening.Reader, hasNews: true);
                book.Follow(race, () => Screen($"row {row}"));
            }
        }

        static string[] TimesIn(string folder) => [.. File.ReadAllLines(Path.Combine(folder, "overlays.txt")).Where(line => line.Length == 8 && line[2] == ':')];
    }

    /// <summary>He sits before his page and tries whether he is heard.</summary>
    [Fact]
    public void Without_a_game_the_first_word_opens_a_folder_and_the_log_alone_does_not()
    {
        var book = Book();
        book.Set(true, 5000);
        Log.Info("something happened before anybody spoke");
        Assert.Empty(Folders);
        var name = book.Hear([1, 2, 3]);
        book.Say("YOU", "one, two, three", name);
        book.Set(false, 5000);
        Assert.Equal("261224-180000_no-game", Path.GetFileName(OnlyFolder));
        Assert.Equal("18:00:00           YOU        one, two, three  [voice/001_180000.wav]", Assert.Single(File.ReadAllLines(Path.Combine(OnlyFolder, "talk.txt"))));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(OnlyFolder, "voice", "001_180000.wav")));
        Assert.Contains("something happened before anybody spoke", File.ReadAllText(Path.Combine(OnlyFolder, "log.txt")), StringComparison.Ordinal);
    }

    [Fact]
    public void Soon_after_a_session_everything_still_belongs_to_it_and_later_no_more()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        book.Set(true, 5000);
        Drive(book, evening, 5);
        book.Look(null, hasNews: false);
        _clock.Advance(300);
        book.Say("YOU", "Where did I lose time?");
        _clock.Advance(3600);
        book.Say("YOU", "Can you hear me?");
        book.Set(false, 5000);
        Assert.Equal(2, Folders.Length);
        Assert.EndsWith("Where did I lose time?", Assert.Single(File.ReadAllLines(Path.Combine(Root, Folders[0], "talk.txt"))), StringComparison.Ordinal);
        Assert.EndsWith("_no-game", Folders[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Our_own_recording_gets_a_second_name_beside_the_rest()
    {
        var (recording, linked) = ("", new List<(string, string)>());
        var evening = new IRacingEvening();
        var book = new DebugBook(Root, new OneAtATime(), _clock)
        {
            Free = _ => _free, Recording = () => recording, Link = (from, to) =>
            {
                linked.Add((from, to));
                return true;
            },
        };
        book.Set(true, 5000);
        Drive(book, evening, 6);
        Assert.Empty(linked);
        recording = Path.Combine(_folder, "recordings", "261224-180000_demo.wsr");
        Drive(book, evening, 12);
        // He marks a moment, and the recording gets the name that keeps it longest.
        recording = Path.Combine(_folder, "recordings", "261224-180000_demo_marked.wsr");
        Drive(book, evening, 12);
        book.Set(false, 5000);
        Assert.Equal((Path.Combine(_folder, "recordings", "261224-180000_demo.wsr"), Path.Combine(OnlyFolder, "261224-180000_demo.wsr")), Assert.Single(linked));
    }

    /// <summary>In the diary of the app something stands every now and then. For that alone nobody wants a folder after every session.</summary>
    [Fact]
    public void Long_after_a_session_a_line_of_the_log_waits_for_the_next_one()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        book.Set(true, 5000);
        Drive(book, evening, 5);
        book.Look(null, hasNews: false);
        for (var hour = 0; hour < 3; hour++)
        {
            _clock.Advance(3600);
            Log.Info($"nobody has driven for {hour + 1} hours");
        }
        Assert.Single(Folders);
        GoToTheRace(evening);
        Drive(book, evening, 5);
        book.Set(false, 5000);
        Assert.Equal(["race", "race"], Folders.Select(name => name[(name.LastIndexOf('_') + 1)..]));
        Assert.Contains("nobody has driven for 1 hours", File.ReadAllText(Path.Combine(Root, Folders[1], "log.txt")), StringComparison.Ordinal);
    }

    /// <summary>
    /// The race thread knows of the next session a moment before its folder is there. A line of the log that came in that very moment sent all
    /// those that waited into the folder of the session before: found when a check at GitHub failed once, with a line of another test.
    /// </summary>
    [Fact]
    public void A_line_that_comes_while_the_next_folder_opens_waits_for_it_with_the_others()
    {
        var worker = new Talkative();
        var (book, evening) = (Book(worker), new IRacingEvening());
        book.Set(true, 5000);
        Drive(book, evening, 5);
        book.Look(null, hasNews: false);
        _clock.Advance(3600);
        Log.Info("nobody has driven for an hour");
        GoToTheRace(evening);
        // From here on something is written into the log before every single piece of work, so also right before the new folder is made.
        worker.Speaks = true;
        Drive(book, evening, 5);
        worker.Speaks = false;
        book.Set(false, 5000);
        Assert.Equal(2, Folders.Length);
        Assert.Contains("nobody has driven for an hour", File.ReadAllText(Path.Combine(Root, Folders[1], "log.txt")), StringComparison.Ordinal);
        Assert.Contains("in between 1\n", File.ReadAllText(Path.Combine(Root, Folders[1], "log.txt")).ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.DoesNotContain("nobody has driven", File.Exists(Path.Combine(Root, Folders[0], "log.txt")) ? File.ReadAllText(Path.Combine(Root, Folders[0], "log.txt")) : "", StringComparison.Ordinal);
    }

    /// <summary>A worker beside which the app writes a line into its log before every piece of work.</summary>
    private sealed class Talkative : IWorker
    {
        private readonly Lock _gate = new();
        private bool _inside;
        private int _lines;
        public bool Speaks { get; set; }

        public void Run(Action job)
        {
            lock (_gate)
            {
                if (Speaks && !_inside)
                {
                    _inside = true;
                    Log.Info($"in between {++_lines}");
                    _inside = false;
                }
                job();
            }
        }
    }

    /// <summary>At the end of summer time, in the middle of a long race: what lay in the file of the same name an hour before was half an hour of the game.</summary>
    [Fact]
    public void When_the_clock_of_the_PC_goes_back_what_was_written_before_stays()
    {
        var (time, evening) = (new SetBack(_clock), new IRacingEvening());
        var book = new DebugBook(Root, new OneAtATime(), time) { Free = _ => _free };
        book.Set(true, 5000);
        Drive(book, evening, 5);
        for (var half = 1; half < 4; half++)
        {
            Drive(book, evening, 1790, 2);
            if (half == 2) time.By = TimeSpan.FromHours(1);
            // One file ends and the next one begins with all the rows that a real game has: so the second is the same.
            Drive(book, evening, 10);
        }
        book.Say("HE", "Last lap.");
        End(book);
        var looks = Looks(OnlyFolder);
        Assert.Equal(["game-180000-2.look", "game-180000.look", "game-183000-2.look", "game-183000.look"], looks.Select(Path.GetFileName));
        Assert.All(looks[..2], file => Assert.InRange(LooksIn(file), 900, 1200));
        Assert.StartsWith("18:30:0", Assert.Single(File.ReadAllLines(Path.Combine(OnlyFolder, "talk.txt"))), StringComparison.Ordinal);
    }

    /// <summary>The clock on the wall. That of the PC itself goes on as it is.</summary>
    private sealed class SetBack(FakeTime time) : TimeProvider
    {
        public TimeSpan By { get; set; }
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override long TimestampFrequency => time.TimestampFrequency;
        public override long GetTimestamp() => time.GetTimestamp();
        public override DateTimeOffset GetUtcNow() => time.GetUtcNow() - By;
    }

    // ---- the room on the disk ----

    [Fact]
    public void The_oldest_sessions_go_first_and_then_the_beginning_of_the_one_that_runs()
    {
        foreach (var (name, size) in ((string, int)[])[("261201-200000_old", 600_000), ("261220-200000_newer", 600_000)])
        {
            Directory.CreateDirectory(Path.Combine(Root, name, "voice"));
            File.WriteAllBytes(Path.Combine(Root, name, "voice", "001.wav"), new byte[size]);
        }
        var (book, evening) = (Book(), new IRacingEvening());
        book.Set(true, 1);
        Drive(book, evening, 1);
        // Assert.Equal(["261220-200000_newer"], Folders);  // 261227-205420 CLA
        // removed  261227-205420 CLA
        // The folder of the race that has just begun may be there already.
        Assert.Equal((false, true), (Folders.Contains("261201-200000_old"), Folders.Contains("261220-200000_newer")));
        // Two hours, with a row every other second. The other rows are of no use here, and take time.
        Drive(book, evening, 7200, 2);
        book.Say("HE", "Last lap.");
        var folder = OnlyFolder;
        Assert.InRange(Size(), 1, 1 << 20);
        // Of two hours half an hour is left: "an hour takes half a megabyte" would be a wrong number.
        Assert.Equal((true, 0), (book.State.Bytes is > 0 and <= 1 << 20, book.State.PerHour));
        var looks = Looks(folder);
        Assert.InRange(looks.Length, 2, 4);
        // The first half hour has gone, and what is left can be read, up to now.
        Assert.DoesNotContain(looks, file => Path.GetFileName(file).StartsWith("game-1800", StringComparison.Ordinal));
        Assert.All(looks, file => Assert.True(LooksIn(file) > 0));
        Assert.True(File.Exists(Path.Combine(folder, "talk.txt")) && File.Exists(Path.Combine(folder, "read-me.txt")));
        book.Set(false, 1);
    }

    private long Size() => new DirectoryInfo(Root).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);

    [Fact]
    public void On_a_full_drive_it_says_so_waits_and_goes_on_when_there_is_room_again()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        _free = Gigabyte / 2;
        book.Set(true, 5000);
        Drive(book, evening, 20);
        book.Say("HE", "Box this lap.");
        Assert.Empty(Folders);
        Assert.Equal(("Less than 1 GB is free on this drive, so nothing more is saved.", "Debug cannot save"), (book.State.Problem, book.Sign));
        _free = 100 * Gigabyte;
        Drive(book, evening, 70);
        book.Say("HE", "Copy.");
        Assert.Equal("", book.State.Problem);
        Assert.StartsWith("Debug is on: ", book.Sign, StringComparison.Ordinal);
        book.Set(false, 5000);
        // What was said meanwhile was kept in mind. The game's own data of that time is lost.
        Assert.Equal(["Box this lap.", "Copy."], File.ReadAllLines(Path.Combine(OnlyFolder, "talk.txt")).Select(line => line[30..]));
        Assert.InRange(LooksIn(Assert.Single(Looks(OnlyFolder))), 100, 1500);
    }

    [Fact]
    public void A_disk_that_refuses_costs_neither_the_race_nor_the_app()
    {
        var place = Path.Combine(RefusingDisk(), "debug");
        var (book, evening, told) = (new DebugBook(place, new OneAtATime(), _clock) { Free = _ => _free }, new IRacingEvening(), 0);
        book.Set(true, 5000);
        Log.Written += Count;
        Drive(book, evening, 60);
        book.Hear(new byte[100]);
        book.Say("YOU", "Hello?");
        Log.Written -= Count;
        Assert.Equal("The files could not be written. Is the disk full?", book.State.Problem);
        // It tries again and again, and the log hears of it once.
        Assert.Equal(1, told);
        File.Delete(Path.GetDirectoryName(place)!);
        Drive(book, evening, 15);
        Assert.Equal("", book.State.Problem);
        book.Set(false, 5000);
        Assert.Single(Directory.GetFiles(Assert.Single(Directory.GetDirectories(place)), "talk.txt"));

        void Count(string line) => told += line.Contains(" error debug: ", StringComparison.Ordinal) ? 1 : 0;
    }

    [Fact]
    public void When_somebody_deletes_the_folder_a_new_one_goes_on_where_he_is()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        book.Set(true, 5000);
        Drive(book, evening, 20);
        Directory.Delete(Root, recursive: true);
        Drive(book, evening, 90);
        book.Say("HE", "Last lap.");
        book.Set(false, 5000);
        Assert.True(File.Exists(Path.Combine(OnlyFolder, "read-me.txt")) && File.Exists(Path.Combine(OnlyFolder, "talk.txt")));
        // The new file begins with everything the game has, or nobody could read it.
        using var played = new LookStage(Assert.Single(Looks(OnlyFolder)), NoCars.Instance);
        var (frame, news) = (new Frame(), 0);
        while (played.Next())
            if (played.Reader.Read(frame) == ReadResult.Fresh) news++;
        // It looks after its file once a minute, and with every line that it writes: one of the log, where other tests write too, and nothing of these ninety seconds is lost.
        Assert.InRange(news, 500, 1810);
    }

    /// <summary>With every line of the talk it is seen that the folder has gone, and then the game's own data need a new file too.</summary>
    [Fact]
    public void When_the_folder_goes_the_game_is_kept_again_within_seconds()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        book.Set(true, 5000);
        Drive(book, evening, 62);
        Directory.Delete(Root, recursive: true);
        var gone = evening.Frame.SessionTime;
        book.Say("HE", "Last lap.");
        Drive(book, evening, 20);
        book.Set(false, 5000);
        using var played = new LookStage(Assert.Single(Looks(OnlyFolder)), NoCars.Instance);
        var frame = new Frame();
        while (played.Next() && played.Reader.Read(frame) != ReadResult.Fresh)
        {
        }
        Assert.InRange(frame.SessionTime - gone, 0, 11);
    }

    [Fact]
    public void Deleting_takes_all_of_it_and_a_session_that_runs_goes_on()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        book.Set(true, 5000);
        Drive(book, evening, 20);
        book.Say("HE", "Go.");
        book.Delete();
        Assert.Equal((0, "Debug is on: nothing yet"), (Folders.Length, book.Sign));
        Drive(book, evening, 20);
        Assert.Single(Looks(OnlyFolder));
        book.Set(false, 5000);
        Assert.Equal("", book.Sign);
        Assert.True(book.State.Bytes > 0);
        book.Delete();
        Assert.Equal((0, 0), (Folders.Length, book.State.Bytes));
    }

    /// <summary>The page says that the drive is full, and he does something about it on the same page.</summary>
    [Fact]
    public void Whoever_makes_room_by_deleting_does_not_wait_until_it_looks_again()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        book.Set(true, 5000);
        Drive(book, evening, 20);
        _free = Gigabyte / 2;
        Drive(book, evening, 60);
        Assert.Equal("Debug cannot save", book.Sign);
        _free = 2 * Gigabyte;
        book.Delete();
        Assert.Equal("Debug is on: nothing yet", book.Sign);
        Drive(book, evening, 20);
        Assert.Single(Looks(OnlyFolder));
        book.Set(false, 5000);
    }

    [Fact]
    public void How_much_an_hour_takes_is_measured_at_what_was_written()
    {
        foreach (var (name, minutes, size) in ((string, int, int)[])[("261220-200000_race", 90, 30_000_000), ("261221-200000_practice", 30, 10_000_000), ("261222-200000_no-game", 0, 7_000_000)])
        {
            Directory.CreateDirectory(Path.Combine(Root, name));
            var file = Path.Combine(Root, name, minutes == 0 ? "talk.txt" : "game-200000.look");
            File.WriteAllBytes(file, new byte[size]);
            File.SetLastWriteTime(file, new DateTime(2026, 12, int.Parse(name[4..6]), 20, 0, 0).AddMinutes(minutes));
        }
        // Also when it is off and has just been started: he wants to know before he switches it on again.
        var state = Look();
        Assert.Equal((47_000_000, 20_000_000, ""), (state.Bytes, state.PerHour, state.Problem));

        DebugState Look()
        {
            var book = Book();
            _ = book.State;
            return book.State;
        }
    }

    // ---- off ----

    [Fact]
    public void While_it_is_off_nobody_works_nothing_is_written_and_the_race_thread_leaves_no_garbage()
    {
        var (disk, evening) = (new Later(), new IRacingEvening());
        var book = Book(disk);
        book.Set(false, 5000);
        disk.Finish();
        Func<IReadOnlyList<ShownText>> never = static () => throw new InvalidOperationException("nobody may ask for the texts");
        evening.Until(20);
        Garbage.AssertNone(() => Garbage.Of(() =>
        {
            for (var i = 0; i < 1000; i++)
            {
                book.Look(evening.Reader, hasNews: true);
                book.Follow(evening.Race, never);
            }
        }));
        book.Say("HE", "Go.");
        book.Add("ai.txt", "What is the fuel?");
        Log.Info("nothing of this is kept");
        Assert.Equal((0, "", false), (disk.Count, book.Sign, Directory.Exists(Root)));
    }

    [Fact]
    public void An_ordinary_look_at_the_game_leaves_no_garbage_either()
    {
        var (disk, evening) = (new Later(), new IRacingEvening());
        var book = Book(disk);
        book.Set(true, 5000);
        Drive(book, evening, 30);
        disk.Finish();
        Garbage.AssertNone(() =>
        {
            var sum = 0L;
            for (var i = 0; i < 120; i++)
            {
                evening.Step();
                _clock.Advance(1 / 60.0);
                sum += Garbage.Of(() => book.Look(evening.Reader, hasNews: true));
            }
            // The list in which the jobs wait here grows now and then.
            disk.Finish();
            return sum > 1000 ? sum : 0;
        });
        book.Set(false, 5000);
        disk.Finish();
    }

    [Fact]
    public void Switched_off_and_on_again_it_begins_another_folder_and_writes_nothing_meanwhile()
    {
        var (book, evening) = (Book(), new IRacingEvening());
        book.Set(true, 5000);
        Drive(book, evening, 10);
        book.Set(false, 5000);
        var size = Size();
        Drive(book, evening, 10);
        book.Say("HE", "Nobody writes this down.");
        Assert.Equal((1, size), (Folders.Length, Size()));
        book.Set(true, 5000);
        Drive(book, evening, 10);
        book.Set(false, 5000);
        Assert.Equal(2, Folders.Length);
        Assert.Single(Looks(Path.Combine(Root, Folders[1])));
    }

    /// <summary>He updates the app while he looks for a fault. The switch has had another meaning before, and its limit is new.</summary>
    [Fact]
    public void A_new_version_finds_it_switched_on()
    {
        File.WriteAllText(Path.Combine(_folder, "settings.json"), """{ "format": 1, "limits": { "maxCpuPercent": 5, "maxMemoryMb": 4096, "debug": true } }""");
        var store = new SettingsStore(_folder);
        Assert.Equal((true, 5000), (store.Current.Limits.Debug, store.Current.Limits.DebugMaxMb));
        Assert.Equal((false, 5000), (new AppSettings().Limits.Debug, new AppSettings().Limits.DebugMaxMb));
        store.Commit();
        store.Flush();
        Assert.True(JsonDocument.Parse(File.ReadAllText(Path.Combine(_folder, "settings.json"))).RootElement.GetProperty("limits").GetProperty("debug").GetBoolean());
    }
}
