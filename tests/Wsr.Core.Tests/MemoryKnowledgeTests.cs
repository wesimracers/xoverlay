using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

public sealed class MemoryKnowledgeTests : IDisposable
{
    private static readonly KnowledgeKey Pace = new("pace", Sim.IRacing, "iracing-435", "acuraarx06gtp");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");
    private readonly Later _worker = new();

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void What_is_saved_is_there_at_once_and_after_a_restart()
    {
        var store = Open();
        store.Save(Pace, new Learned([1.5f, float.NaN], []) { GameBuild = "2026.12.16.02" }, LearnedJson.Default.Learned);
        Assert.Equal(1.5f, store.Load(Pace, LearnedJson.Default.Learned)!.Laps[0]);     // the disk has not seen it yet
        _worker.Finish();
        var after = Open().Load(Pace, LearnedJson.Default.Learned)!;
        Assert.Equal([1.5f, float.NaN], after.Laps);
        Assert.Equal("2026.12.16.02", after.GameBuild);
        Assert.Equal(DateTimeOffset.Now, after.SavedAt, TimeSpan.FromMinutes(1));
        Assert.Null(Open().Load(Pace with { Car = "other" }, LearnedJson.Default.Learned));
    }

    /// <summary>Both are signed in for days, each with his own copy of the app on the shared folder. They drive one after the other.</summary>
    [Fact]
    public void What_another_user_of_the_folder_has_learned_meanwhile_is_not_lost()
    {
        Open().Save(Pace, new Learned([1], []), LearnedJson.Default.Learned);
        _worker.Finish();
        var (anna, ben, wet) = (Open(), Open(), Pace with { Topic = "wet" });
        anna.IsShared = ben.IsShared = true;
        _worker.Finish();
        Assert.Null(ben.Load(wet, LearnedJson.Default.Learned));
        Drive(anna, Pace, 2);
        Drive(anna, wet, 3);
        Drive(ben, Pace, 4);
        Drive(ben, wet, 5);
        Drive(anna, Pace, 6);
        Assert.Equal([1, 2, 4, 6], Open().Load(Pace, LearnedJson.Default.Learned)!.Laps);
        Assert.Equal([3, 5], Open().Load(wet, LearnedJson.Default.Learned)!.Laps);

        void Drive(KnowledgeStore store, KnowledgeKey key, float lap)
        {
            Thread.Sleep(20);       // the clock of the files is a coarse one
            store.Save(key, new Learned([.. store.Load(key, LearnedJson.Default.Learned)?.Laps ?? [], lap], []), LearnedJson.Default.Learned);
            _worker.Finish();
        }
    }

    [Fact]
    public void People_can_read_the_files()
    {
        var store = Open();
        store.Save(Pace, new Learned([1.5f, 2], [new Spot(0.25f, "T1"), new Spot(0.5f, "T4")]), LearnedJson.Default.Learned);
        _worker.Finish();
        var lines = File.ReadAllLines(Path.Combine(_folder, "iracing", "iracing-435", "acuraarx06gtp", "pace.json"));
        Assert.Contains("  \"Laps\": [1.5,2],", lines);
        Assert.Contains("    {\"Place\":0.25,\"Name\":\"T1\"},", lines);
    }

    [Fact]
    public void Text_that_would_fail_later_on_the_worker_fails_at_once() =>
        Assert.Throws<ArgumentException>(() => Open().Save(Pace, new Learned([], []), WrongJson.Default.Learned));

    [Theory]
    [InlineData("{ \"Laps\": [1.5, 2")]         // cut off
    [InlineData("{ \"Laps\": \"many\" }")]      // whole, but something else
    [InlineData("{ \"Laps\": [1.5], \"Spots\": [], \"Format\": 9 }")]
    [InlineData("")]
    public void A_damaged_or_newer_file_is_left_alone_and_nothing_takes_its_place(string content)
    {
        var file = Write(Pace, content);
        var store = Open();
        Assert.Null(store.Load(Pace, LearnedJson.Default.Learned));
        store.Save(Pace, new Learned([7], []), LearnedJson.Default.Learned);
        _worker.Finish();
        Assert.Equal(content, File.ReadAllText(file));
        Assert.Equal(1, store.LeftAlone);
        store.Erase(track: "iracing-435");
        store.Load(Pace, LearnedJson.Default.Learned);
        store.Save(Pace, new Learned([7], []), LearnedJson.Default.Learned);
        _worker.Finish();
        Assert.Equal((0, 7f), (store.LeftAlone, Open().Load(Pace, LearnedJson.Default.Learned)!.Laps[0]));
    }

    [Fact]
    public void A_newer_file_is_noticed_also_by_somebody_who_only_saves()
    {
        var file = Write(Pace, "{ \"Laps\": [1.5], \"Spots\": [], \"Format\": 9 }");
        var store = Open();
        store.Save(Pace, new Learned([7], []), LearnedJson.Default.Learned);
        _worker.Finish();
        Assert.Contains("\"Format\": 9", File.ReadAllText(file), StringComparison.Ordinal);
    }

    [Fact]
    public void After_a_power_cut_the_version_before_is_used()
    {
        var store = Open();
        foreach (var lap in (float[])[1, 2])
        {
            store.Save(Pace, new Learned([lap], []), LearnedJson.Default.Learned);
            _worker.Finish();
        }
        Write(Pace, "{ \"La");
        Assert.Equal(1, Open().Load(Pace, LearnedJson.Default.Learned)!.Laps[0]);
    }

    /// <summary>Some parts ask as soon as they are made, long before the worker has read the folder.</summary>
    [Fact]
    public void Knowledge_is_there_before_the_worker_has_read_the_files()
    {
        Write(Pace, "{ \"Laps\": [42], \"Spots\": [] }");
        var store = new KnowledgeStore(_folder, _worker);
        Assert.Equal(42, store.Load(Pace, LearnedJson.Default.Learned)!.Laps[0]);
        store.Save(Pace, new Learned([43], []), LearnedJson.Default.Learned);
        store.Save(Pace with { Track = "new" }, new Learned([1], []), LearnedJson.Default.Learned);
        _worker.Finish();
        Assert.Equal(43, store.Load(Pace, LearnedJson.Default.Learned)!.Laps[0]);
        Assert.Equal((43, 1), (Open().Load(Pace, LearnedJson.Default.Learned)!.Laps[0], Open().Load(Pace with { Track = "new" }, LearnedJson.Default.Learned)!.Laps[0]));
    }

    [Fact]
    public void What_is_erased_before_the_worker_has_read_the_files_is_gone_too()
    {
        Write(Pace, "{ \"Laps\": [42], \"Spots\": [] }");
        var store = new KnowledgeStore(_folder, _worker);
        store.Erase();
        var remembered = store.Load(Pace, LearnedJson.Default.Learned);
        _worker.Finish();
        if (remembered is not null) store.Save(Pace, remembered, LearnedJson.Default.Learned);
        _worker.Finish();
        Assert.Null(store.Load(Pace, LearnedJson.Default.Learned));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Too_many_files_cost_the_oldest_one_and_never_what_could_not_be_read(bool error)
    {
        for (var i = 0; i < 4; i++) File.SetLastWriteTimeUtc(Write(Pace with { Track = $"iracing-{i}" }, $"{{ \"Laps\": [{i}], \"Spots\": [], \"Format\": {(i == 1 ? 9 : 1)} }}"), DateTime.UtcNow.AddDays(-i));
        if (error) Directory.CreateDirectory(Path.Combine(_folder, "iracing", "iracing-3", Pace.Car, "pace.json.bak"));     // cannot be deleted like a file: the reading ends there
        var store = new KnowledgeStore(_folder, _worker, mostFiles: 3);
        _worker.Finish();
        Assert.Equal((0, 2, null), (Laps(0), Laps(2), Laps(3)));
        store.Save(Pace with { Track = "iracing-1" }, new Learned([7], []), LearnedJson.Default.Learned);
        _worker.Finish();
        Assert.Contains("\"Format\": 9", File.ReadAllText(Path.Combine(_folder, "iracing", "iracing-1", Pace.Car, "pace.json")), StringComparison.Ordinal);

        float? Laps(int track) => store.Load(Pace with { Track = $"iracing-{track}" }, LearnedJson.Default.Learned)?.Laps[0];
    }

    [Fact]
    public void Erasing_takes_a_track_a_car_or_everything_and_nothing_else()
    {
        KnowledgeKey[] keys =
        [
            Pace, Pace with { Car = "gt3" }, Pace with { Track = "iracing-18" }, new("incidents", Sim.IRacing, "iracing-435"), new("fuel", Sim.LeMansUltimate, "lmu-monza", "gt3"), new("words", Sim.None),
        ];
        var store = Open();
        foreach (var key in keys) store.Save(key, new Learned([1], []), LearnedJson.Default.Learned);
        _worker.Finish();
        bool[] Known(KnowledgeStore from) => [.. keys.Select(key => from.Load(key, LearnedJson.Default.Learned) is not null)];

        store.Erase("iracing-435", "acuraarx06gtp");
        _worker.Finish();
        Assert.Equal([false, true, true, true, true, true], Known(Open()));
        store.Erase(track: "iracing-435");
        _worker.Finish();
        Assert.Equal([false, false, true, false, true, true], Known(Open()));
        store.Erase(car: "gt3");
        _worker.Finish();
        Assert.Equal([false, false, true, false, false, true], Known(Open()));
        Assert.Equal(Known(Open()), Known(store));
        store.Erase();
        _worker.Finish();
        Assert.Empty(store.Places);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder));
    }

    [Fact]
    public void A_running_session_cannot_bring_back_what_was_erased()
    {
        var store = Open();
        store.Save(Pace, new Learned([1], []), LearnedJson.Default.Learned);
        _worker.Finish();
        var remembered = store.Load(Pace, LearnedJson.Default.Learned)!;
        store.Erase();
        store.Save(Pace, remembered, LearnedJson.Default.Learned);     // the end of the session
        _worker.Finish();
        Assert.Null(store.Load(Pace, LearnedJson.Default.Learned));    // the next session begins with nothing
        store.Save(Pace, new Learned([2], []), LearnedJson.Default.Learned);
        _worker.Finish();
        Assert.Equal(2, Open().Load(Pace, LearnedJson.Default.Learned)!.Laps[0]);
    }

    [Theory]
    [InlineData("..\\..\\windows")]
    [InlineData("../../etc/passwd")]
    [InlineData("C:\\Users")]
    [InlineData("con")]
    [InlineData("stockcars\\camaro 2024")]
    [InlineData("Nürburgring / Combined <24h>")]
    [InlineData("")]
    public void No_name_from_a_game_leaves_the_folder(string name)
    {
        var store = Open();
        store.Save(new KnowledgeKey("pace", Sim.RFactor2, name, name), new Learned([1], []), LearnedJson.Default.Learned);
        _worker.Finish();
        var file = Assert.Single(Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories));
        Assert.Matches("^rfactor2/[-a-zü0-9]{3,60}/[-a-zü0-9]{3,60}/pace\\.json$", Path.GetRelativePath(_folder, file).Replace('\\', '/'));
        Assert.NotNull(Open().Load(new KnowledgeKey("pace", Sim.RFactor2, name, name), LearnedJson.Default.Learned));
    }

    [Fact]
    public void Names_that_look_alike_stay_apart()
    {
        string[] names = ["Ferrari 499P", "Ferrari-499P", "ferrari 499p", "ferrari-499p"];
        Assert.Equal(4, names.Select(FileName.Unique).Distinct().Count());
        Assert.Equal("ferrari-499p", FileName.Unique("ferrari-499p"));
    }

    [Fact]
    public void A_full_disk_loses_nothing_until_the_app_ends()
    {
        File.WriteAllText(_folder, "a file where the folder should be");
        var store = Open();
        store.Save(Pace, new Learned([5], []), LearnedJson.Default.Learned);
        _worker.Finish();
        Assert.Equal(5, store.Load(Pace, LearnedJson.Default.Learned)!.Laps[0]);
        File.Delete(_folder);
    }

    private KnowledgeStore Open()
    {
        var store = new KnowledgeStore(_folder, _worker);
        _worker.Finish();
        return store;
    }

    private string Write(KnowledgeKey key, string content)
    {
        var file = Path.Combine(_folder, "iracing", key.Track, key.Car, key.Topic + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        return file;
    }
}

public sealed record Spot(float Place, string Name);

public sealed record Learned(IReadOnlyList<float> Laps, IReadOnlyList<Spot> Spots) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(Learned))]
internal sealed partial class LearnedJson : JsonSerializerContext;

[JsonSerializable(typeof(Learned))]
internal sealed partial class WrongJson : JsonSerializerContext;
