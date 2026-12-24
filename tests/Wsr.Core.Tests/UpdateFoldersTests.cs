using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>Own or shared data for several Windows users: nobody loses anything on the way there or back.</summary>
public sealed class UpdateFoldersTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wsr-folders").FullName;

    private string Shared => Path.Combine(_root, "shared");

    private string User(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private static void Put(string folder, string file, string text)
    {
        var path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string Get(string folder, string file) => File.ReadAllText(Path.Combine(folder, file));

    private static Folders Open(string own, string version = "1.4.0") => Folders.Open(own, new Version(version));

    private static void Say(string own, string shared, bool leaving = false) => new DataPlace { SharedFolder = shared, Leaving = leaving }.Save(own);

    /// <summary>Anna has raced for a while and shares.</summary>
    private string Anna()
    {
        var anna = User("anna");
        Put(anna, "settings.json", "Anna's overlays");
        Put(anna, "knowledge/iracing/pace.json", "Anna's laps");
        Put(anna, "secrets.dat", "Anna's keys");
        Put(anna, "logs/wesimracers.log", "Anna's log");
        Put(anna, "quiet.json", "a setting of Anna's Windows");
        Directory.CreateDirectory(Shared);
        Say(anna, Shared);
        return anna;
    }

    [Fact]
    public void Who_shares_nothing_has_one_folder()
    {
        var own = User("anna");
        Assert.Equal(new Folders(own, own), Open(own));
    }

    [Fact]
    public void Sharing_begins_with_what_the_first_one_has_but_never_with_his_keys()
    {
        var anna = Anna();
        Assert.Equal(new Folders(anna, Shared), Open(anna));
        Assert.Equal(("Anna's overlays", "Anna's laps"), (Get(Shared, "settings.json"), Get(Shared, "knowledge/iracing/pace.json")));
        Assert.Equal(["knowledge", "newest-version", "settings.json"], Directory.GetFileSystemEntries(Shared).Select(Path.GetFileName).Order());
        Assert.Equal("Anna's overlays", Get(anna, "settings.json"));
    }

    [Fact]
    public void Who_joins_later_uses_what_is_there_and_keeps_his_own()
    {
        Open(Anna());
        var ben = User("ben");
        Put(ben, "settings.json", "Ben's overlays");
        Say(ben, Shared);
        Assert.Equal(Shared, Open(ben).Data);
        Assert.Equal(("Anna's overlays", "Ben's overlays"), (Get(Shared, "settings.json"), Get(ben, "settings.json")));
    }

    [Fact]
    public void Who_leaves_takes_everything_along_as_it_is_now()
    {
        var anna = Anna();
        Open(anna);
        Put(Shared, "settings.json", "changed together");
        Put(Shared, "recordings/race.wsr", "a race of both");
        Put(Shared, "shared-logins.dat", "keys of both");
        Say(anna, Shared, leaving: true);
        Assert.Equal(new Folders(anna, anna, Left: Shared), Open(anna));
        Assert.Equal(("changed together", "a race of both", "Anna's laps", "Anna's keys"), (Get(anna, "settings.json"), Get(anna, "recordings/race.wsr"), Get(anna, "knowledge/iracing/pace.json"), Get(anna, "secrets.dat")));
        Assert.Equal("Anna's overlays", Get(anna, "before sharing/settings.json"));
        Assert.False(File.Exists(Path.Combine(anna, "shared-logins.dat")));
        // The others go on, and the next start of Anna is an ordinary one.
        Assert.Equal("changed together", Get(Shared, "settings.json"));
        Put(Shared, "settings.json", "changed without her");
        Assert.Equal(new Folders(anna, anna), Open(anna));
        Assert.Equal("changed together", Get(anna, "settings.json"));
    }

    [Fact]
    public void A_shared_folder_that_is_gone_or_closed_leaves_the_user_with_his_own_and_one_word_about_it()
    {
        var anna = Anna();
        Directory.Delete(Shared);
        var folders = Open(anna);
        Assert.Equal((anna, anna), (folders.Own, folders.Data));
        Assert.Contains("gone or closed to you", folders.Problem);
        Assert.Equal(new Folders(anna, anna), Open(anna));
        Assert.Equal("Anna's overlays", Get(anna, "settings.json"));
    }

    [Fact]
    public void When_copying_breaks_off_the_user_stays_where_he_was_and_it_is_tried_again()
    {
        var anna = Anna();
        // Something is in the way: a folder where a file belongs.
        Directory.CreateDirectory(Path.Combine(Shared, "settings.json", "in the way"));
        var folders = Open(anna);
        Assert.Equal(anna, folders.Data);
        Assert.Contains("could not be copied", folders.Problem);
        Directory.Delete(Path.Combine(Shared, "settings.json"), recursive: true);
        Assert.Equal(new Folders(anna, Shared), Open(anna));

        Put(anna, "arriving", "a file where a folder belongs");
        Say(anna, Shared, leaving: true);
        folders = Open(anna);
        Assert.Equal((Shared, true), (folders.Data, folders.Problem.Length > 0));
        Assert.Equal("Anna's overlays", Get(anna, "settings.json"));
    }

    [Fact]
    public void Whoever_has_an_older_version_than_the_others_hears_about_it()
    {
        var anna = Anna();
        Assert.Null(Open(anna).Ahead);
        var ben = User("ben");
        Say(ben, Shared);
        Assert.Equal(new Version(1, 4, 0), Open(ben, "1.3.4").Ahead);
        Assert.Null(Open(ben, "1.4.1").Ahead);
        Assert.Equal(new Version(1, 4, 1), Open(anna).Ahead);
    }

    [Fact]
    public void Two_who_are_signed_in_at_the_same_time_do_not_write_over_each_other()
    {
        var (anna, ben) = (new SettingsStore(Shared), new SettingsStore(Shared));
        anna.Master.Look.MetricUnits = false;
        anna.Commit();
        anna.Flush();
        // The app does this once a second.
        ben.ReloadIfNewer();
        ben.Master.General.CheckForUpdates = false;
        ben.Commit();
        ben.Flush();
        anna.ReloadIfNewer();
        Assert.Equal((false, false), (anna.Current.Look.MetricUnits, anna.Current.General.CheckForUpdates));
        Assert.Equal((false, false), (ben.Current.Look.MetricUnits, ben.Current.General.CheckForUpdates));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
