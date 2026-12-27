using Wsr.App.Host;
using Wsr.Core.Settings;
using Wsr.Core.Ui;

namespace Wsr.App.Tests;

/// <summary>The folder for everything, as the app handles it: the copy runs beside it, never beside a game, and the start after it takes the new place.</summary>
public sealed class FolderServiceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wsr-folder-service-").FullName;
    private volatile bool _plays;

    public FolderServiceTests()
    {
        Directory.CreateDirectory(Usual);
        File.WriteAllText(Path.Combine(Usual, "settings.json"), "{ }");
        File.WriteAllText(Path.Combine(Usual, "credentials.json"), "locked");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Usual => Path.Combine(_root, "usual");
    private string Other => Path.Combine(_root, "disk", "sim");

    private FolderService Service() => new(Usual, new Folders(Usual, Usual), () => Path.Combine(_root, "clips"), () => _plays, static () => { });

    private static async Task Until(Func<bool> isSo)
    {
        for (var i = 0; i < 400 && !isSo(); i++) await Task.Delay(25);
        Assert.True(isSo());
    }

    [Fact]
    public async Task It_copies_while_no_game_runs_and_the_next_start_uses_the_new_folder()
    {
        _plays = true;
        using var service = Service();
        Assert.Equal((Usual, true, Health.Off), (service.Home, service.CanMove, service.State.Health));
        Assert.Contains(service.Places, place => place.Name == "Clips" && place.Folder == Path.Combine(_root, "clips"));
        Assert.Contains(service.Places, place => place.Name == "Keys and sign-ins" && place.Folder == Usual);
        Assert.Equal("A game is running. Do this after the race.", service.MoveTo(Other));
        _plays = false;
        Assert.StartsWith("This folder belongs to the program itself.", service.MoveTo(Path.Combine(AppContext.BaseDirectory, "data")), StringComparison.Ordinal);
        Assert.Equal("", service.MoveTo(Other));
        await Until(() => service.WaitsForStart);
        Assert.Equal((Other, Health.Waiting, ""), (service.MovesTo, service.State.Health, service.Note));
        // Until that start everything is used where it was, and the start takes the new place.
        Assert.Equal("locked", File.ReadAllText(Path.Combine(Usual, "credentials.json")));
        Assert.Equal(Other, DataFolder.Finish(Usual, new DateTime(2026, 12, 27, 12, 0, 0)));
        Assert.Equal(("{ }", "locked"), (File.ReadAllText(Path.Combine(Other, "settings.json")), File.ReadAllText(Path.Combine(Other, "credentials.json"))));
        // The app of the next start shows what was left behind, and deletes it only on his word.
        using var next = new FolderService(Usual, new Folders(Other, Other), () => Path.Combine(_root, "clips"), () => _plays, static () => { });
        var before = Path.Combine(Usual, "before the move 2026-12-27 12-00-00");
        Assert.Equal((Other, "", before), (next.Home, next.MovesTo, next.Before.Folder));
        next.DeleteBefore();
        await Until(() => next.Before.Folder.Length == 0);
        Assert.False(Directory.Exists(before));
        Assert.Equal("locked", File.ReadAllText(Path.Combine(Other, "credentials.json")));
    }

    [Fact]
    public async Task A_copy_waits_for_the_end_of_the_race_and_he_can_change_his_mind()
    {
        using var service = Service();
        Assert.Equal("", service.MoveTo(Other));
        await Until(() => service.WaitsForStart);
        service.Stay();
        Assert.Equal(("", false, Health.Off), (service.MovesTo, service.WaitsForStart, service.State.Health));
        Assert.Equal(Usual, DataFolder.Finish(Usual, DateTime.Now));
        // What was copied lies there still, and the same folder can be taken again: only what is new is copied then.
        File.WriteAllText(Path.Combine(Usual, "laps.json"), "[ ]");
        _plays = true;
        var note = new DataFolder { MovesTo = Other };
        note.Save(Usual);
        using var later = Service();
        later.Check();
        await Task.Delay(100);
        Assert.False(later.WaitsForStart || File.Exists(Path.Combine(Other, "laps.json")));
        _plays = false;
        later.Check();
        await Until(() => later.WaitsForStart);
        Assert.Equal("[ ]", File.ReadAllText(Path.Combine(Other, "laps.json")));
    }
}
