using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>His words: "everything that is generated after install ... user should select where". Nothing is lost on the way, and the old place stays until he deletes it.</summary>
public sealed class FoldersTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 27, 11, 20, 33);
    private readonly string _root = Directory.CreateTempSubdirectory("wsr-folders-").FullName;
    private readonly StandInApp _app = new();
    private readonly StandInFolders _desk;

    public FoldersTests()
    {
        _app.Settings.General.FirstRunDone = true;
        _desk = _app.Extras.OfType<StandInFolders>().Single();
        Put(Usual, "settings.json", "{ \"a\": 1 }");
        Put(Usual, "credentials.json", "locked");
        Put(Usual, Path.Combine("races_summary", "81234567.json"), "{}");
        Put(Usual, Path.Combine("scripts", "lights.ps1", "lights.ps1"), "Write-Host on");
        Put(Usual, "running", "0.2.1");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Usual => Path.Combine(_root, "usual");
    private string Other => Path.Combine(_root, "disk", "sim");

    private static void Put(string folder, string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
        File.WriteAllText(Path.Combine(folder, file), text);
    }

    private static string Read(string folder, string file) => File.ReadAllText(Path.Combine(folder, file));

    /// <summary>As the app does it: the note, the copy beside the running app, and then a start.</summary>
    private string Move(string from, string to)
    {
        Assert.Equal("", DataFolder.Check(from, to, []));
        var note = DataFolder.Load(Usual);
        note.MovesTo = to;
        note.Save(Usual);
        File.WriteAllText(Path.Combine(to, DataFolder.Arriving), "");
        Assert.Empty(DataFolder.Copy(from, to).Failed);
        note.IsCopied = true;
        note.Save(Usual);
        return DataFolder.Finish(Usual, Now);
    }

    [Fact]
    public void Everything_goes_to_the_folder_he_names_and_the_old_place_keeps_what_it_had()
    {
        Assert.Equal(Usual, DataFolder.Finish(Usual, Now));
        var note = new DataFolder { MovesTo = Other };
        note.Save(Usual);
        Directory.CreateDirectory(Other);
        File.WriteAllText(Path.Combine(Other, DataFolder.Arriving), "");
        var first = DataFolder.Copy(Usual, Other);
        Assert.Equal((4, 0), (first.Files, first.Failed.Count));
        // As long as not everything was copied once, a start changes nothing: it would take as long as the copy.
        Assert.Equal(Usual, DataFolder.Finish(Usual, Now));
        note.IsCopied = true;
        note.Save(Usual);
        // He goes on using the app until he starts it again.
        Put(Usual, "settings.json", "{ \"a\": 2, \"b\": 3 }");
        Put(Usual, Path.Combine("logs", "today.log"), "ended");

        Assert.Equal(Other, DataFolder.Finish(Usual, Now));
        Assert.Equal(("{ \"a\": 2, \"b\": 3 }", "locked", "{}", "Write-Host on", "ended"),
            (Read(Other, "settings.json"), Read(Other, "credentials.json"), Read(Other, Path.Combine("races_summary", "81234567.json")), Read(Other, Path.Combine("scripts", "lights.ps1", "lights.ps1")), Read(Other, Path.Combine("logs", "today.log"))));
        // The mark of one start and the note of the move are no data.
        Assert.Equal(["credentials.json", "logs", "races_summary", "scripts", "settings.json"], Directory.GetFileSystemEntries(Other).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        note = DataFolder.Load(Usual);
        var before = Path.Combine(Usual, "before the move 2026-12-27 11-20-33");
        Assert.Equal((Other, "", false, "", before), (note.Folder, note.MovesTo, note.IsCopied, note.Problem, note.Before));
        Assert.Equal(Other, note.Now(Usual));
        Assert.Equal("locked", Read(before, "credentials.json"));
        Assert.Equal([before], Directory.GetFileSystemEntries(Usual).Where(static entry => !Path.GetFileName(entry).StartsWith(DataFolder.FileName, StringComparison.Ordinal)));
        // The next start finds it there and copies nothing.
        Assert.Equal(Other, DataFolder.Finish(Usual, Now.AddDays(1)));
        Assert.Equal(0, DataFolder.Copy(Usual, Other).Files);
    }

    [Fact]
    public void He_can_go_on_to_a_third_folder_and_back_home()
    {
        Assert.Equal(Other, Move(Usual, Other));
        var third = Path.Combine(_root, "third");
        Put(Other, "settings.json", "{ \"a\": 5 }");
        Assert.Equal(third, Move(Other, third));
        Assert.Equal("{ \"a\": 5 }", Read(third, "settings.json"));
        // What he has left holds nothing but the old files, each time.
        Assert.Equal(["before the move 2026-12-27 11-20-33"], Directory.GetFileSystemEntries(Other).Select(Path.GetFileName));
        Put(third, "settings.json", "{ \"a\": 6 }");
        Assert.Equal(Usual, Move(third, Usual));
        var note = DataFolder.Load(Usual);
        Assert.Equal(("", Usual, "{ \"a\": 6 }"), (note.Folder, note.Now(Usual), Read(Usual, "settings.json")));
        // Only by his own click, and only what the app has put aside itself.
        Assert.True(DataFolder.DeleteOld(note.Before, Usual, Usual));
        Assert.False(Directory.Exists(third));
        Assert.True(DataFolder.DeleteOld(Path.Combine(Usual, "scripts"), Usual, Usual));
        Assert.True(File.Exists(Path.Combine(Usual, "scripts", "lights.ps1", "lights.ps1")));
    }

    [Fact]
    public void A_folder_that_cannot_take_it_is_refused_in_plain_words()
    {
        Assert.Equal("Choose a folder with its whole path.", DataFolder.Check(Usual, "sim", []));
        Assert.Equal("Everything lies there already.", DataFolder.Check(Usual, Usual + Path.DirectorySeparatorChar, []));
        Assert.StartsWith("Choose a folder that does not lie in the present one", DataFolder.Check(Usual, Path.Combine(Usual, "new"), []), StringComparison.Ordinal);
        Assert.StartsWith("Choose a folder that does not lie in the present one", DataFolder.Check(Usual, _root, []), StringComparison.Ordinal);
        Assert.StartsWith("This folder belongs to the program itself.", DataFolder.Check(Usual, Path.Combine(_root, "program", "data"), [Path.Combine(_root, "program")]), StringComparison.Ordinal);
        Put(Other, "holiday.jpg", "his own");
        Assert.StartsWith("This folder is not empty.", DataFolder.Check(Usual, Other, []), StringComparison.Ordinal);
        Assert.Equal("his own", Read(Other, "holiday.jpg"));
        // One that the app has begun to fill may be chosen again.
        File.WriteAllText(Path.Combine(Other, DataFolder.Arriving), "");
        Assert.Equal("", DataFolder.Check(Usual, Other, []));
        if (OperatingSystem.IsWindows()) Assert.StartsWith("Choose a folder on a disk that is always in this PC.", DataFolder.Check(Usual, @"\\server\share\sim", []), StringComparison.Ordinal);
    }

    [Fact]
    public void When_the_copy_is_not_whole_everything_stays_where_it_was()
    {
        var note = new DataFolder { MovesTo = Other, IsCopied = true };
        note.Save(Usual);
        // Something else stands where a folder has to be.
        Put(Other, "scripts", "a file");
        Assert.Equal(Usual, DataFolder.Finish(Usual, Now));
        note = DataFolder.Load(Usual);
        Assert.Equal(("", "", false), (note.Folder, note.MovesTo, note.IsCopied));
        Assert.StartsWith("Your files could not all be copied to the new folder, so everything is where it was.", note.Problem, StringComparison.Ordinal);
        Assert.Equal(("locked", "a file"), (Read(Usual, "credentials.json"), Read(Other, "scripts")));
        Assert.Equal(Usual, DataFolder.Finish(Usual, Now));
    }

    [Fact]
    public void A_copy_that_was_stopped_goes_on_where_it_was()
    {
        using var stop = new CancellationTokenSource();
        var seen = new List<long>();
        Assert.Throws<OperationCanceledException>(() => DataFolder.Copy(Usual, Other, bytes =>
        {
            seen.Add(bytes);
            stop.Cancel();
        }, stop.Token));
        Assert.Single(seen);
        Assert.Single(Directory.GetFiles(Other, "*", SearchOption.AllDirectories));
        Assert.Equal(3, DataFolder.Copy(Usual, Other).Files);
        Assert.Equal((4, 31L), DataFolder.Measure(Usual));
    }

    // ---- the page ----

    private Stage Open() => new Stage(_app, [new HomePage(), new GeneralPage()], 1180, 2400).Open("General");

    [Fact]
    public void The_page_says_what_lies_where_and_opens_it()
    {
        var stage = Open();
        Assert.True(stage.Shows("Where your files are") && stage.Shows(@"credentials.json. Windows opens it only in your account on this PC. C:\data\wesimracers"), stage.Read());
        stage.Click("Open the folder");
        Assert.Equal(@"C:\data\wesimracers", stage.Links[^1]);
        _desk.CanMove = false;
        Assert.False(stage.Send(default).Shows("Another folder for all of it"));
    }

    [Fact]
    public void He_chooses_another_folder_and_sees_how_far_it_is()
    {
        var stage = Open();
        (stage.Folder, _desk.Trouble) = (@"E:\holiday", "This folder is not empty. Choose an empty one, or make a new one.");
        stage.Click("Choose a folder");
        Assert.True(stage.Shows("This folder is not empty."), stage.Read());
        Assert.Equal("", _desk.MovesTo);
        (stage.Folder, _desk.Trouble) = (@"E:\sim", "");
        stage.Click("Choose a folder");
        Assert.Equal(@"move to E:\sim", _desk.Asked[^1]);
        _desk.Copied = (300 << 20, 1200 << 20);
        Assert.True(stage.Send(default).Shows("300 MB of 1.2 GB. It rests while a game runs."), stage.Read());
        _desk.WaitsForStart = true;
        Assert.True(stage.Send(default).Shows(@"Everything is copied to E:\sim. From its next start on wesimracers uses that folder."), stage.Read());
        stage.Click("Leave it where it is");
        Assert.Equal(("stay", ""), (_desk.Asked[^1], _desk.MovesTo));
        Assert.True(stage.Shows(@"What was copied to E:\sim lies there still"), stage.Read());
    }

    [Fact]
    public void The_old_files_go_only_after_a_second_click()
    {
        _desk.Before = (@"C:\data\wesimracers\before the move 2026-12-27 11-20-33", 3L << 30);
        var stage = Open();
        Assert.True(stage.Shows("3.1 GB. Nobody uses it any more."), stage.Read());
        stage.Click("Delete it").Click("Keep it");
        Assert.Empty(_desk.Asked);
        stage.Click("Delete it").Click("Delete 3.1 GB for good");
        Assert.Equal("delete the old files", _desk.Asked[^1]);
        Assert.False(stage.Shows("From before the move"));
    }
}
