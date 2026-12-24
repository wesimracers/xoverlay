using Wsr.App.Host;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Tests;

/// <summary>For one trial on the build machine: every step runs in another Windows account.</summary>
public sealed class TwoAccounts
{
    private const string Root = @"C:\two", Shared = Root + @"\shared";
    private static readonly Version Now = new(1, 4, 0);

    private static string Own => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wesimracers");

    private static string IdOf(string name) => File.ReadAllText($@"{Root}\{name}.id").Trim();

    private static void Wish(bool shares)
    {
        var place = DataPlace.Load(Own);
        place.Shares = shares;
        place.Save(Own);
    }

    [Fact]
    public void Step()
    {
        var step = File.ReadAllText($@"{Root}\step.txt").Trim();
        var settings = Path.Combine(Shared, "settings.json");
        switch (step)
        {
            case "anna shares":
                Directory.CreateDirectory(Path.Combine(Own, "knowledge"));
                File.WriteAllText(Path.Combine(Own, "settings.json"), "of anna");
                File.WriteAllText(Path.Combine(Own, "knowledge", "pace.json"), "laps of anna");
                Assert.Null(DataHome.People(Shared));
                DataHome.Allow(Shared, [DataHome.Me, IdOf("ben")]);
                Assert.Equal(new[] { DataHome.Me, IdOf("ben") }.Order(), DataHome.People(Shared)!.Order());
                Wish(true);
                Assert.Equal(new Folders(Own, Shared), Folders.Open(Own, Shared, DataHome.Me, Now));
                break;
            case "ben joins":
                Assert.Equal([IdOf("anna")], Folders.UsersOf(Shared));
                Assert.Contains(DataHome.Me, DataHome.People(Shared)!);
                Wish(true);
                Assert.Equal(new Folders(Own, Shared), Folders.Open(Own, Shared, DataHome.Me, Now));
                Assert.Equal("of anna", File.ReadAllText(settings));
                foreach (var text in new[] { "of ben 1"u8.ToArray(), "of ben 2"u8.ToArray() }) SafeFile.Write(settings, text);
                SafeFile.Write(Path.Combine(Shared, "knowledge", "pace.json"), "laps of both"u8.ToArray());
                break;
            case "anna goes on":
                Assert.Equal(new Folders(Own, Shared), Folders.Open(Own, Shared, DataHome.Me, Now));
                Assert.Equal(("of ben 2", "laps of both"), (File.ReadAllText(settings), File.ReadAllText(Path.Combine(Shared, "knowledge", "pace.json"))));
                SafeFile.Write(settings, "of anna again"u8.ToArray());
                break;
            case "carl looks in":
                Assert.Null(DataHome.People(Shared));
                Assert.ThrowsAny<UnauthorizedAccessException>(() => Directory.GetFiles(Shared));
                Assert.ThrowsAny<UnauthorizedAccessException>(() => File.ReadAllText(settings));
                Assert.ThrowsAny<Exception>(() => DataHome.Allow(Shared, [DataHome.Me]));
                Assert.ThrowsAny<Exception>(() => Directory.Move(Shared, Shared + " of carl"));
                break;
            case "ben shuts anna out":
                Assert.Equal("of anna again", File.ReadAllText(settings));
                DataHome.Allow(Shared, [DataHome.Me]);
                Folders.KeepOnly(Shared, [DataHome.Me]);
                Assert.Equal([DataHome.Me], DataHome.People(Shared)!);
                Assert.Equal([DataHome.Me], Folders.UsersOf(Shared));
                break;
            case "anna is out":
                Assert.Null(DataHome.People(Shared));
                Assert.ThrowsAny<UnauthorizedAccessException>(() => File.ReadAllText(settings));
                // She made the folder. That gives her no right any more.
                Assert.ThrowsAny<Exception>(() => DataHome.Allow(Shared, [DataHome.Me]));
                var folders = Folders.Open(Own, Shared, DataHome.Me, Now);
                Assert.Equal(Own, folders.Data);
                Assert.Contains("closed to you", folders.Problem);
                Assert.Equal("of anna", File.ReadAllText(Path.Combine(Own, "settings.json")));
                break;
            case "ben leaves":
                Wish(false);
                Assert.Equal(new Folders(Own, Own), Folders.Open(Own, Shared, DataHome.Me, Now));
                Assert.Equal("of anna again", File.ReadAllText(Path.Combine(Own, "settings.json")));
                Assert.False(Directory.Exists(Shared));
                break;
            case "carl makes it first":
                Directory.CreateDirectory(Shared);
                DataHome.Allow(Shared, [DataHome.Me, IdOf("anna")]);
                var rights = new DirectoryInfo(Shared).GetAccessControl();
                rights.RemoveAccessRuleAll(new(new System.Security.Principal.SecurityIdentifier(DataHome.Me), System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
                new DirectoryInfo(Shared).SetAccessControl(rights);
                break;
            case "anna does not trust it":
                Assert.True(Directory.Exists(Shared));
                Assert.Null(DataHome.People(Shared));
                break;
            default: Assert.Fail($"no step {step}"); break;
        }
    }
}
