using Wsr.Core.Settings;
using Wsr.Core.Update;

namespace Wsr.Core.Tests;

/// <summary>Own or shared data for several Windows users: nobody loses anything on the way there or back.</summary>
public sealed class UpdateFoldersTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wsr-folders").FullName;

    private string Shared => Path.Combine(_root, "shared");

    private static void Put(string folder, string file, string text)
    {
        var path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string Get(string folder, string file) => File.ReadAllText(Path.Combine(folder, file));

    /// <summary>A Windows user who has raced alone so far.</summary>
    private string User(string name)
    {
        var own = Path.Combine(_root, name);
        Put(own, "settings.json", $"overlays of {name}");
        Put(own, "knowledge/iracing/pace.json", $"laps of {name}");
        Put(own, "secrets.dat", $"keys of {name}");
        Put(own, "logs/wesimracers.log", $"log of {name}");
        Put(own, "quiet.json", $"something about the Windows of {name}");
        Put(own, "window.json", $"where the window stood on the monitors of {name}");
        Put(own, "telemetry-files.txt", $"files in the documents of {name}");
        Put(own, "old-telemetry.txt", $"which old drives of {name} were read");
        Put(own, "notes/some-track/20261201-200000.wav", $"the voice of {name}");
        Put(own, "debug/261201-200000_race/talk.txt", $"every word of {name}");
        Put(own, "workshop/changes.json", $"what was changed for {name}, beside a gigabyte of tools");
        return own;
    }

    private Folders Start(string own, string version = "1.4.0") => Folders.Open(own, Shared, Path.GetFileName(own), new Version(version));

    /// <summary>What the switch on the page does. The shared folder is made at once, everything else happens at the next start.</summary>
    private void Wish(string own, bool shares)
    {
        if (shares) Directory.CreateDirectory(Shared);
        var place = DataPlace.Load(own);
        place.Shares = shares;
        place.Save(own);
    }

    private string Sharing(string name)
    {
        var own = User(name);
        Wish(own, true);
        Assert.Equal(new Folders(own, Shared), Start(own));
        return own;
    }

    [Fact]
    public void Who_shares_nothing_has_one_folder()
    {
        var anna = User("anna");
        Assert.Equal(new Folders(anna, anna), Start(anna));
    }

    [Fact]
    public void Sharing_begins_with_what_the_first_one_has_but_never_with_his_keys()
    {
        var anna = Sharing("anna");
        Assert.Equal(("overlays of anna", "laps of anna"), (Get(Shared, "settings.json"), Get(Shared, "knowledge/iracing/pace.json")));
        Assert.Equal(["knowledge", "settings.json", "used by anna"], Directory.GetFileSystemEntries(Shared).Select(Path.GetFileName).Order());
        Assert.Equal("overlays of anna", Get(anna, "settings.json"));
    }

    [Fact]
    public void Who_joins_later_uses_what_is_there_and_keeps_his_own()
    {
        Sharing("anna");
        var ben = Sharing("ben");
        Assert.Equal(("overlays of anna", "overlays of ben"), (Get(Shared, "settings.json"), Get(ben, "settings.json")));
        Assert.Equal(["anna", "ben"], Folders.UsersOf(Shared).Order());
    }

    [Fact]
    public void Who_leaves_takes_everything_along_as_it_is_now_and_the_last_one_takes_the_folder()
    {
        var (anna, ben) = (Sharing("anna"), Sharing("ben"));
        Put(Shared, "settings.json", "changed together");
        Put(Shared, "recordings/race.wsr", "a race of both");
        Put(Shared, "shared-logins.dat", "keys of both");
        Wish(anna, false);
        Assert.Equal(new Folders(anna, anna), Start(anna));
        Assert.Equal(("changed together", "a race of both", "laps of anna", "keys of anna"), (Get(anna, "settings.json"), Get(anna, "recordings/race.wsr"), Get(anna, "knowledge/iracing/pace.json"), Get(anna, "secrets.dat")));
        Assert.Equal("overlays of anna", Get(Directory.GetDirectories(anna, "before sharing*").Single(), "settings.json"));
        Assert.Equal(["debug", "knowledge", "logs", "notes", "old-telemetry.txt", "place.json", "place.json.bak", "quiet.json", "recordings", "secrets.dat", "settings.json", "telemetry-files.txt", "window.json", "workshop"], Directory.GetFileSystemEntries(anna).Select(entry => Path.GetFileName(entry)!).Where(name => !name.StartsWith("before", StringComparison.Ordinal)).Order());
        // Ben goes on, and the next start of Anna is an ordinary one.
        Put(Shared, "settings.json", "changed without her");
        Assert.Equal(new Folders(anna, anna), Start(anna));
        Assert.Equal("changed together", Get(anna, "settings.json"));
        Assert.Equal(new Folders(ben, Shared), Start(ben));

        Wish(ben, false);
        Assert.Equal(new Folders(ben, ben), Start(ben));
        // The one of Anna would say that everything of his is read already.
        Assert.Equal(("changed without her", "which old drives of ben were read"), (Get(ben, "settings.json"), Get(ben, "old-telemetry.txt")));
        Assert.False(Directory.Exists(Shared));
    }

    [Fact]
    public void Whoever_changes_his_mind_before_the_next_start_has_everything_as_it_was()
    {
        var anna = User("anna");
        Wish(anna, true);
        Wish(anna, false);
        // The switch tidies up at once: nobody else has come yet.
        Assert.True(Folders.Leave(Shared, "anna"));
        Assert.False(Directory.Exists(Shared));
        Assert.Equal(new Folders(anna, anna), Start(anna));
        Assert.Equal("overlays of anna", Get(anna, "settings.json"));

        // The same when there is a setup that he could have had.
        Sharing("ben");
        Wish(anna, true);
        Wish(anna, false);
        Assert.True(Folders.Leave(Shared, "anna"));
        Assert.Equal(new Folders(anna, anna), Start(anna));
        Assert.Equal(("overlays of anna", "overlays of ben"), (Get(anna, "settings.json"), Get(Shared, "settings.json")));

        // And the other way round: whoever wanted to leave and stays has never been away.
        var ben = Path.Combine(_root, "ben");
        Wish(ben, false);
        Wish(ben, true);
        Assert.Equal(new Folders(ben, Shared), Start(ben));
    }

    [Fact]
    public void Somebody_who_was_invited_and_never_came_keeps_nobody_from_leaving_or_sharing_again()
    {
        var anna = Sharing("anna");
        Wish(anna, false);
        Start(anna);
        Assert.False(Directory.Exists(Shared));
        Put(anna, "settings.json", "newer overlays of anna");
        Wish(anna, true);
        Assert.Equal(new Folders(anna, Shared), Start(anna));
        Assert.Equal("newer overlays of anna", Get(Shared, "settings.json"));
    }

    [Fact]
    public void Whoever_is_switched_off_by_the_others_does_not_count_any_more()
    {
        var anna = Sharing("anna");
        Sharing("ben");
        Folders.KeepOnly(Shared, ["anna", "never came"]);
        Assert.Equal(["anna"], Folders.UsersOf(Shared));
        Wish(anna, false);
        Start(anna);
        Assert.False(Directory.Exists(Shared));
    }

    [Fact]
    public void What_could_not_be_deleted_long_ago_does_not_come_back()
    {
        Put(Shared, "settings.json", "very old overlays");
        Sharing("anna");
        Assert.Equal("overlays of anna", Get(Shared, "settings.json"));
    }

    [Fact]
    public void A_shared_folder_that_is_gone_or_closed_leaves_the_user_with_his_own_and_one_word_about_it()
    {
        var anna = Sharing("anna");
        Directory.Delete(Shared, recursive: true);
        var folders = Start(anna);
        Assert.Equal((anna, anna), (folders.Own, folders.Data));
        Assert.Contains("gone or closed to you", folders.Problem);
        Assert.Equal(new Folders(anna, anna), Start(anna));
        Assert.Equal("overlays of anna", Get(anna, "settings.json"));
    }

    [Fact]
    public void When_copying_breaks_off_the_user_stays_where_he_was_and_it_is_tried_again()
    {
        var anna = User("anna");
        // Something is in the way: a folder where a file belongs.
        Directory.CreateDirectory(Path.Combine(Shared, "settings.json", "in the way"));
        Wish(anna, true);
        var folders = Start(anna);
        Assert.Equal(anna, folders.Data);
        Assert.Contains("could not be copied", folders.Problem);
        Assert.Empty(Folders.UsersOf(Shared));
        Directory.Delete(Path.Combine(Shared, "settings.json"), recursive: true);
        Assert.Equal(new Folders(anna, Shared), Start(anna));

        Put(anna, "arriving", "a file where a folder belongs");
        Wish(anna, false);
        folders = Start(anna);
        Assert.Equal((Shared, true), (folders.Data, folders.Problem.Length > 0));
        Assert.Equal("overlays of anna", Get(anna, "settings.json"));
    }

    [Fact]
    public void Whoever_has_an_older_version_than_the_others_hears_about_it_as_long_as_that_is_true()
    {
        var (anna, ben) = (Sharing("anna"), Sharing("ben"));
        Assert.Equal(new Version(1, 5, 0), (Start(ben, "1.5.0"), Start(anna)).Item2.Ahead);
        // His workshop has made a program of his own out of the same version: nobody else can have that one.
        Assert.Null((Start(ben, "1.4.0.7"), Start(anna)).Item2.Ahead);
        Assert.Null(Start(anna, "1.5.1").Ahead);
        Assert.Equal(new Version(1, 5, 1), Start(ben, "1.5.0").Ahead);
        // Anna goes back, because the new one gave her trouble.
        Start(anna, "1.4.0");
        Assert.Null(Start(ben, "1.5.0").Ahead);
    }

    [Fact]
    public void Two_who_are_signed_in_at_the_same_time_do_not_write_over_each_other()
    {
        var (anna, ben) = (new SettingsStore(Shared), new SettingsStore(Shared));
        anna.Master.Look.MetricUnits = false;
        anna.Commit();
        anna.Flush();
        // The app does this once a second. On an older Windows two files written within sixteen milliseconds have the same time.
        Thread.Sleep(20);
        ben.ReloadIfNewer();
        ben.Master.General.CheckForUpdates = false;
        ben.Commit();
        ben.Flush();
        anna.ReloadIfNewer();
        Assert.Equal((false, false), (anna.Current.Look.MetricUnits, anna.Current.General.CheckForUpdates));
        Assert.Equal((false, false), (ben.Current.Look.MetricUnits, ben.Current.General.CheckForUpdates));
    }

    /// <summary>The builds before 0.1.0 all called themselves 1.0.0. The other one still has such a build, and that is the older of the two.</summary>
    [Fact]
    public void A_trial_build_of_the_other_one_is_no_newer_version()
    {
        var (anna, ben) = (User("anna"), User("ben"));
        Wish(anna, true);
        Start(anna, "1.0.0");
        Wish(ben, true);
        Assert.Null(Start(ben, "0.1.0").Ahead);
        Assert.Equal(new Version(0, 1, 0), Start(anna, "1.0.0").Ahead);
        Start(ben, "0.2.0");
        Assert.Equal(new Version(0, 2, 0), Start(anna, "0.1.0").Ahead);
    }

    [Theory]
    [InlineData("1.0.0", "0.1.0", true)]
    [InlineData("1.0.0.3", "0.1.0", true)]
    [InlineData("1.0.0", "1.0.0.1", true)]
    [InlineData("0.1.0", "1.0.0", false)]
    [InlineData("0.1.0", "0.1.0", false)]
    [InlineData("0.1.0", "0.1.0.1", true)]
    [InlineData("0.1.0", "0.2.0", true)]
    [InlineData("0.9.0", "1.0.1", true)]
    [InlineData("1.0.1", "0.9.0", false)]
    public void Everybody_agrees_which_version_is_the_older_one(string one, string other, bool isOlder) => Assert.Equal(isOlder, new Version(one).IsOlderThan(new Version(other)));

    /// <summary>Everybody can put a folder into ProgramData, with a mark for somebody else in it and settings that start a program of his.</summary>
    [Fact]
    public void A_folder_that_a_stranger_has_prepared_changes_nothing_for_who_has_never_shared()
    {
        var anna = User("anna");
        Put(Shared, "settings.json", "a program of a stranger on a button");
        Put(Shared, "used by anna", "1.4.0");
        Assert.Equal(new Folders(anna, anna), Start(anna));
        Assert.Equal("overlays of anna", Get(anna, "settings.json"));
        // The same after she has shared once and has come home.
        Directory.Delete(Shared, recursive: true);
        Wish(anna, true);
        Start(anna);
        Wish(anna, false);
        Start(anna);
        Put(Shared, "settings.json", "a program of a stranger on a button");
        Put(Shared, "used by anna", "1.4.0");
        Assert.Equal(new Folders(anna, anna), Start(anna));
        Assert.Equal("overlays of anna", Get(anna, "settings.json"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
