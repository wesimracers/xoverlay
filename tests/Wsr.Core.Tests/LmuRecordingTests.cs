using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Wsr.Core.Games;
using Wsr.Core.Games.Lmu;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>
/// LMU's own recordings. The file in these tests was invented and written with the version of DuckDB that LMU uses, see
/// LmuDrive.py: a circle of 2000 m driven to the left, with everything odd that real recordings have.
/// </summary>
public sealed class LmuRecordingTests : IDisposable
{
    private const double Radius = 2000 / Math.Tau;
    private static readonly byte[] Drive = Unpack();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("wsr-lmu");
    private readonly KeptKnowledge _knowledge = new();

    public LmuRecordingTests() => _folder.CreateSubdirectory("Telemetry");

    public void Dispose() => _folder.Delete(recursive: true);

    private static byte[] Unpack()
    {
        using var packed = new GZipStream(typeof(LmuRecordingTests).Assembly.GetManifestResourceStream("LmuDrive")!, CompressionMode.Decompress);
        var plain = new MemoryStream();
        packed.CopyTo(plain);
        return plain.ToArray();
    }

    private LmuRecording Recordings() => new(() => _folder.FullName, new CarNames(_knowledge), RunAtOnce.Instance);

    private async Task<RecordedRun> Run() => Assert.Single(await Recordings().RunsAsync((await Recordings().NewestAsync(1, default))[0], default));

    private string Put(string name, byte[] content, int age = 0)
    {
        var path = Path.Combine(_folder.FullName, "Telemetry", name);
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 5, 9, 12, 0, 0, DateTimeKind.Utc).AddMinutes(-age));
        return path;
    }

    /// <summary>Another text of the same length somewhere in the file, with the checksums made right again.</summary>
    private static byte[] Change(string old, string now)
    {
        var bytes = (byte[])Drive.Clone();
        var (from, to) = (Encoding.UTF8.GetBytes(old), Encoding.UTF8.GetBytes(now));
        Assert.Equal(from.Length, to.Length);
        for (var at = bytes.AsSpan().IndexOf(from); at >= 0; at = bytes.AsSpan().IndexOf(from)) to.CopyTo(bytes.AsSpan(at));
        MakeSums(bytes);
        return bytes;
    }

    private static void MakeSums(byte[] bytes)
    {
        const int headers = 3 * 4096, block = 16_384;
        for (var at = 0; at < bytes.Length; at += at < headers ? 4096 : block)
        {
            var part = bytes.AsSpan(at, at < headers ? 4096 : block);
            ulong sum = 5381;
            foreach (var word in MemoryMarshal.Cast<byte, ulong>(part[8..])) sum ^= word * 0xbf58476d1ce4e5b9;
            MemoryMarshal.Write(part, in sum);
        }
    }

    // ---- laps ----

    [Fact]
    public async Task A_drive_becomes_laps_with_stints_and_the_games_own_times()
    {
        Put("ring.duckdb", Drive);
        var session = Assert.Single(await Recordings().NewestAsync(5, default));
        Assert.Equal((new DateTimeOffset(2026, 5, 1, 18, 0, 0, TimeSpan.Zero), "Test Ring - Oval", "Test Team 2026 #7:LM", "Practice"), (session.At, session.Track, session.Car, session.Kind));
        var laps = await Recordings().LapsAsync(session, default);
        // Lap 5 has a hole of 0.6 s in the clock, lap 6 does not count, and lap 7 ends with a stop before the line.
        Assert.Equal([(4, 1, true, false, false), (5, 1, false, false, true), (6, 1, false, false, true), (7, 1, false, true, true), (8, 2, true, false, true), (9, 2, false, false, true), (10, 2, false, true, false)],
            laps.Select(lap => (lap.Number, lap.Stint, lap.OutLap, lap.InLap, lap.Complete)));
        Assert.Equal([float.NaN, 40.541f, float.NaN, 64.562f, 44.936f, 40.522f, float.NaN], laps.Select(lap => MathF.Round(lap.Time, 3)));
    }

    [Fact]
    public async Task Heights_are_those_of_the_car_and_not_of_a_single_slip()
    {
        Put("ring.duckdb", Drive);
        var laps = await Recordings().LapsAsync((await Recordings().NewestAsync(1, default))[0], default);
        var (kerb, slip) = (laps.First(lap => lap.Number == 5).Heights, laps.First(lap => lap.Number == 9).Heights);
        // 50 mm, less 5 mm at 50 m/s, and between 42 and 58 m/s on this track.
        Assert.Equal((0.0433f, 0.0465f, 0.03f), (kerb[0].Low, kerb[0].High, kerb[1].Low));
        Assert.Equal((0.0643f, 0.0675f), (slip[3].Low, slip[3].High));
        Assert.InRange(slip[3].Mean, 0.0655f, 0.0665f);
        Assert.True(float.IsNaN(kerb[4].Low) && laps[0].SplitterDips == -1);        // LMU has no sensor under the splitter
    }

    [Fact]
    public async Task What_there_is_to_learn_carries_the_same_marks_as_a_live_lap()
    {
        Put("ring.duckdb", Drive);
        var run = await Run();
        Assert.Equal((SessionKind.Practice, "lmu-test-ring-oval", 2000f, ""), (run.Kind, run.Track.Key, MathF.Round(run.Track.LengthMetres), run.GameBuild));
        Assert.Equal([LapMarks.Out | LapMarks.Incomplete, LapMarks.FreshTyres, LapMarks.Invalid | LapMarks.OffTrack, LapMarks.In | LapMarks.Refuelled | LapMarks.Slow, LapMarks.Out, LapMarks.FreshTyres, LapMarks.In | LapMarks.Incomplete | LapMarks.TrackChanged],
            run.Laps.Select(lap => lap.Lap.Marks));
        // A lap that does not count is measured by us.
        Assert.Equal(40.53f, run.Laps[2].Lap.Time, 0.011f);
        // The setup names the tyres of the start. Those of the stop are only another place in a list we do not have.
        Assert.Equal([(1, 1, 'M'), (2, 2, 'M'), (3, 3, 'M'), (4, 4, '\0'), (1, 1, '\0'), (2, 2, '\0'), (3, 3, '\0')], run.Laps.Select(lap => ((int)lap.Lap.StintLap, (int)lap.Lap.TyreLaps, lap.Lap.Tyre)));
        // One value says that the tank is empty, and at the stop 20 litres go in: neither is fuel used.
        Assert.All(run.Laps.Skip(1).Take(5), lap => Assert.Equal(1.5f, lap.Lap.FuelUsed, 0.015f));
        Assert.All(run.Laps, lap => Assert.True(float.IsNaN(lap.Lap.EnergyUsed)));     // 66500001792 percent
        Assert.Equal((1, 3), (run.Laps[0].Lap.Wetness, run.Laps[^1].Lap.Wetness));
    }

    [Fact]
    public async Task Every_ten_metres_the_trace_shows_where_the_car_was_and_what_it_did()
    {
        Put("ring.duckdb", Drive);
        var run = await Run();
        Assert.Equal([0, 200, 200, 200, 200, 200, 0], run.Laps.Select(lap => lap.Trace.Count));
        foreach (var lap in run.Laps.Where(lap => lap.Lap.Number is 5 or 9))
        {
            Assert.Equal(0, lap.Trace[0].Time);
            for (var i = 1; i < lap.Trace.Count; i++)
            {
                var (point, before, angle) = (lap.Trace[i], lap.Trace[i - 1], i * 10 / Radius);
                var speed = 50 + (8 * Math.Sin(Math.Tau * i * 10 / 500));
                // Where the clock has its hole the car drove 33 metres unseen: there the values lie between the ends of the hole.
                var isHole = lap.Lap.Number == 5 && i is >= 99 and <= 103;
                Assert.Equal(speed, point.Speed, isHole ? 3 : 0.1f);
                Assert.Equal(10, (point.Time - before.Time) * (point.Speed + before.Speed) / 2, isHole ? 2 : 0.25f);
                Assert.Equal((Radius * Math.Cos(angle), Radius * Math.Sin(angle)), (point.X, point.Y), (one, two) => Math.Abs(one.Item1 - two.Item1) < 1 && Math.Abs(one.Item2 - two.Item2) < 1);
                // The wheel is turned a fifth of the way to the left, of 540 degrees from end to end; the push is to the left as well.
                Assert.Equal(double.DegreesToRadians(54), point.Steering, 0.001);
                Assert.Equal(speed * speed / Radius, point.LatAccel, isHole ? 1 : 0.15);
            }
            Assert.Equal((0.8f, 0f, 5), (lap.Trace[3].Throttle, lap.Trace[3].Brake, (int)lap.Trace[3].Gear));
            Assert.Equal((0f, 0.3f, 4), (lap.Trace[30].Throttle, lap.Trace[30].Brake, (int)lap.Trace[30].Gear));
        }
    }

    [Fact]
    public async Task The_fastest_clean_lap_is_there_to_drive_against()
    {
        Put("ring.duckdb", Drive);
        var run = await Run();
        var best = run.Best!;
        // Lap 5 is as fast, but in its hole nobody knows what he did.
        Assert.Equal((run.Laps[5].Lap.Time, 1000, 2000f), (best.Time, best.Steps, MathF.Round(best.Length)));
        for (var place = 0; place < 2000; place += 25)
        {
            Assert.Equal(50 + (8 * MathF.Sin(MathF.Tau * place / 500)), best.SpeedAt(place / 2000f), 0.15f);
            // He is on the throttle for the first and the last quarter of every 500 metres. The file has the pedals ten times a second.
            if (place % 250 != 125) Assert.Equal(place % 500 is < 125 or > 375 ? (204, 0) : (0, 76), ((int, int))(best.PedalsAt((place + 8) / 2000f).Throttle, best.PedalsAt((place + 8) / 2000f).Brake));
        }
        Assert.Equal((5, 4), (best.PedalsAt(0.03f).Gear, best.PedalsAt(0.15f).Gear));
    }

    // ---- setup, car and session ----

    [Fact]
    public async Task The_setup_comes_with_its_limits_and_a_number_that_knows_it_again()
    {
        Put("ring.duckdb", Drive);
        var setup = (await Run()).Setup!;
        Assert.Equal(("P3", new SettingPosition(3, 0, 7), new SettingPosition(5, 0, 10, Locked: true)), (setup.Values["SUSPENSION/FrontAntiSway"], setup.Positions["SUSPENSION/FrontAntiSway"], setup.Positions["REARWING/RW"]));
        Assert.False(setup.Values.ContainsKey("ENGINE/EngineBoost"));                                                   // this car has none
        var print = await PrintOf(Drive);
        Assert.NotEqual(0, print);
        Assert.Equal(print, await PrintOf(Change("\"value\": 60, \"minValue\"", "\"value\": 55, \"minValue\"")));       // less fuel
        Assert.Equal(print, await PrintOf(Change("\"value\": 11, \"minValue\"", "\"value\": 10, \"minValue\"")));       // other tyres
        Assert.Equal(print, await PrintOf(Change("-2.0 deg", "-2,0 deg")));                                             // another language
        Assert.NotEqual(print, await PrintOf(Change("\"value\": 20, \"minValue\"", "\"value\": 19, \"minValue\"")));    // another camber

        async Task<long> PrintOf(byte[] file)
        {
            Put("ring.duckdb", file);
            return (await Run()).SetupPrint;
        }
    }

    [Fact]
    public async Task Whose_drive_it_was_is_not_read()
    {
        Put("ring.duckdb", Drive);
        var run = await Run();
        var everything = string.Join('\n', run.Setup!.Values.Concat([new("", run.ToString())]));
        Assert.DoesNotContain("Private Person", everything);
        Assert.DoesNotContain("7650000", everything);
    }

    [Fact]
    public async Task A_car_that_was_on_track_once_is_known_on_the_next_evening()
    {
        Put("ring.duckdb", Drive);
        var game = new FakeGame(Sim.LeMansUltimate, _knowledge);
        game.Cars.Add(new FakeCar { Slot = 1, Driver = "Me", Vehicle = "Test Team 2026 #7:LM", Model = "Porsche 911 GT3 R LMGT3", IsPlayer = true });
        game.Step();
        game.Reader.Close();
        var session = (await Recordings().NewestAsync(1, default))[0];
        var run = Assert.Single(await Recordings().RunsAsync(session, default));
        Assert.All((string[])[session.Car, run.Car.Path, run.Setup!.CarPath], car => Assert.Equal("Porsche 911 GT3 R LMGT3", car));
    }

    [Fact]
    public async Task Drives_of_one_session_stay_together_and_the_newest_session_comes_first()
    {
        Put("b.duckdb", Drive, age: 20);
        Put("c.duckdb", Drive, age: 10);
        Put("a.duckdb", Change("2026-05-01T18_00", "2026-05-01T09_30"), age: 30);
        Put("d.duckdb", Change("Practice", "Race\0\0\0\0"), age: 5);
        var sessions = await Recordings().NewestAsync(100, default);
        Assert.Equal([1, 2, 1], sessions.OrderBy(session => session.At).ThenBy(session => session.Kind.Length > 4 ? 0 : 1).Select(session => session.Files.Count));
        var pair = sessions.First(session => session.Files.Count == 2);
        Assert.Equal(["b.duckdb", "c.duckdb"], pair.Files.Select(Path.GetFileName));
        Assert.Equal([1, 1, 1, 1, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4], (await Recordings().LapsAsync(pair, default)).Select(lap => lap.Stint));
        Assert.Equal(2, (await Recordings().NewestAsync(2, default)).Sum(session => session.Files.Count));
    }

    // ---- files that are not for us ----

    [Fact]
    public async Task A_file_the_game_still_writes_or_never_finished_is_left_alone()
    {
        var path = Put("ring.duckdb", Drive);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Empty(await Recordings().NewestAsync(5, default));
        Assert.Single(await Recordings().NewestAsync(5, default));
        File.WriteAllBytes(path + ".wal", [1, 2, 3]);           // the game crashed while it recorded
        Assert.Empty(await Recordings().NewestAsync(5, default));
    }

    [Fact]
    public async Task On_the_track_the_newest_file_belongs_to_the_game()
    {
        var old = Put("old.duckdb", Drive, age: 60);
        Put("new.duckdb", Change("2026-05-01T18_00", "2026-05-01T19_00"));
        var driving = true;
        var recordings = new LmuRecording(() => _folder.FullName, new CarNames(_knowledge), RunAtOnce.Instance, () => driving);
        Assert.Equal(old, Assert.Single(Assert.Single(await recordings.NewestAsync(5, default)).Files));
        driving = false;
        Assert.Equal(2, (await recordings.NewestAsync(5, default)).Count);
    }

    [Fact]
    public async Task Broken_files_harm_nothing_but_themselves()
    {
        var random = new Random(3);
        Put("half.duckdb", Drive[..500_000]);
        Put("bit.duckdb", [.. Drive.Select((value, i) => i == 400_000 ? (byte)(value ^ 16) : value)]);
        Put("empty.duckdb", []);
        Put("text.duckdb", "This is a text."u8.ToArray());
        for (var i = 0; i < 2; i++)
        {
            // Nonsense with the right checksums, as from a new version or made by hand.
            var bytes = (byte[])Drive.Clone();
            for (var k = 0; k < 12; k++) bytes[12_288 + random.Next(300_000)] = (byte)random.Next(256);
            MakeSums(bytes);
            Put($"nonsense{i}.duckdb", bytes);
        }
        Put("good.duckdb", Drive);
        var laps = new List<RecordedLap>();
        foreach (var session in await Recordings().NewestAsync(20, default)) laps.AddRange(await Recordings().LapsAsync(session, default));
        Assert.Contains(laps, lap => lap is { Number: 9, Time: > 40.5f and < 40.53f });
    }

    /// <summary>The folder is looked through at every start, on every page and after every drive. A file without a drive in it is worth one line, and that must be readable.</summary>
    [Fact]
    public async Task A_file_that_is_left_out_stands_in_the_diary_once()
    {
        var diary = new List<string>();
        var path = Put("text.duckdb", "This is a text."u8.ToArray());
        File.SetLastWriteTimeUtc(path, new DateTime(2019, 3, 4, 5, 6, 7, DateTimeKind.Utc));
        var said = $"an LMU recording of {File.GetLastWriteTime(path):d MMM HH:mm} is left out. ";
        void Read(string line)
        {
            if (line.Contains(said, StringComparison.Ordinal))
                lock (diary) diary.Add(line);
        }

        Log.Written += Read;
        try
        {
            for (var i = 0; i < 3; i++) Assert.Empty(await Recordings().NewestAsync(5, default));
            Assert.DoesNotContain("Exception", Assert.Single(diary), StringComparison.Ordinal);
            Assert.EndsWith(".", diary[0], StringComparison.Ordinal);
        }
        finally
        {
            Log.Written -= Read;
        }
    }

    [Fact]
    public async Task Without_a_folder_or_after_a_stop_nothing_is_read()
    {
        Assert.Empty(await new LmuRecording(() => "", new CarNames(_knowledge), RunAtOnce.Instance).NewestAsync(5, default));
        Assert.Empty(await new LmuRecording(() => Path.Combine(_folder.FullName, "nowhere"), new CarNames(_knowledge), RunAtOnce.Instance).NewestAsync(5, default));
        Put("ring.duckdb", Drive);
        var session = (await Recordings().NewestAsync(1, default))[0];
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Recordings().RunsAsync(session, new CancellationToken(true)));
    }

    [Fact]
    public void A_column_can_be_longer_than_one_group_of_rows_and_read_in_any_order()
    {
        var file = new DuckFile(new MemoryStream(Drive));
        var column = file.Column("Clutch RPM")!;
        Assert.Equal(130_000, column.Rows);
        foreach (var row in (long[])[0, 129_999, 122_880, 122_879, 5000, 5001, 2047, 2048, 0]) Assert.Equal(1000 + (10.0 * row), column[row]);
        Assert.Throws<ArgumentOutOfRangeException>(() => column[130_000]);
        Assert.Null(file.Column("Clutch RPM", "value2"));
        Assert.Null(file.Column("metadata", "key"));        // texts are no numbers
        Assert.Empty(file.Texts("nothing", "key"));
        Assert.Contains("Leicht bewölkt", file.Texts("metadata", "value"));
    }

    [Fact]
    public void LMU_is_found_in_any_library_of_Steam()
    {
        var library = Path.Combine(_folder.FullName, "Second library");
        Directory.CreateDirectory(Path.Combine(_folder.FullName, "steamapps"));
        File.WriteAllText(Path.Combine(_folder.FullName, "steamapps", "libraryfolders.vdf"), $$"""
            "libraryfolders"
            {
            	"0"
            	{
            		"path"		"{{_folder.FullName.Replace(@"\", @"\\")}}"
            		"apps" { "2399420"		"90000000000" }
            	}
            	"1"
            	{
            		"path"		"{{library.Replace(@"\", @"\\")}}"
            	}
            }
            """);
        Assert.Equal("", LmuFolder.Find(_folder.FullName));
        var userData = Directory.CreateDirectory(Path.Combine(library, "steamapps", "common", "Le Mans Ultimate", "UserData")).FullName;
        Assert.Equal(userData, LmuFolder.Find(_folder.FullName));
        Assert.Equal("", LmuFolder.Find(""));
        Assert.Equal("", LmuFolder.Find(Path.Combine(_folder.FullName, "no Steam")));
    }
}
