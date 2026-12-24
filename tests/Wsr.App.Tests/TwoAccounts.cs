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

    private static void Say(string what) => File.AppendAllText($@"{Root}\said-{Environment.UserName}.txt", what + "\n");

    private static void SayRights(string when)
    {
        const System.Security.AccessControl.AccessControlSections all = System.Security.AccessControl.AccessControlSections.Owner | System.Security.AccessControl.AccessControlSections.Access;
        Say($"-- {when}");
        string Short(string text) => text.Replace(IdOf("anna"), "ANNA").Replace(IdOf("ben"), "BEN").Replace(IdOf("carl"), "CARL");
        Say(Short($"shared: {new DirectoryInfo(Shared).GetAccessControl(all).GetSecurityDescriptorSddlForm(all)}"));
        foreach (var folder in Directory.GetDirectories(Shared)) Say(Short($"{Path.GetFileName(folder)}: {new DirectoryInfo(folder).GetAccessControl(all).GetSecurityDescriptorSddlForm(all)}"));
        foreach (var file in Directory.GetFiles(Shared, "*", SearchOption.AllDirectories)) Say(Short($"{Path.GetFileName(file)}: {new FileInfo(file).GetAccessControl(all).GetSecurityDescriptorSddlForm(all)}"));
    }

    private static bool CanRead(string file)
    {
        try
        {
            File.ReadAllText(file);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Whoever has made a file may change its list at any time, also when he does not stand in it.</summary>
    private static bool LetsMeInAgain(string path)
    {
        try
        {
            var rule = new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(DataHome.Me), System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow);
            if (Directory.Exists(path))
            {
                var rights = new System.Security.AccessControl.DirectorySecurity();
                rights.AddAccessRule(rule);
                new DirectoryInfo(path).SetAccessControl(rights);
            }
            else
            {
                var rights = new System.Security.AccessControl.FileSecurity();
                rights.AddAccessRule(rule);
                new FileInfo(path).SetAccessControl(rights);
            }
            Say($"{Path.GetFileName(path)}: LETS IN {Environment.UserName} AGAIN");
            return true;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            Say($"{Path.GetFileName(path)}: stays closed to {Environment.UserName}");
            return false;
        }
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
            case "anna invites carl as it was":
                var before = new System.Security.AccessControl.DirectorySecurity();
                before.SetAccessRuleProtection(true, false);
                foreach (var id in new[] { DataHome.Me, IdOf("ben"), IdOf("carl"), "S-1-5-18", "S-1-5-32-544" })
                    before.AddAccessRule(new(new System.Security.Principal.SecurityIdentifier(id), System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                new DirectoryInfo(Shared).SetAccessControl(before);
                Say("settings.json: " + new FileInfo(settings).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.All & ~System.Security.AccessControl.AccessControlSections.Audit));
                break;
            case "carl tries":
                foreach (var file in Directory.GetFiles(Shared, "*", SearchOption.AllDirectories)) Say($"{Path.GetFileName(file)}: {(CanRead(file) ? "carl can read it" : "CLOSED to carl")}");
                break;
            case "anna invites carl":
                DataHome.Allow(Shared, [DataHome.Me, IdOf("ben"), IdOf("carl")]);
                break;
            case "carl joins":
                Wish(true);
                Assert.Equal(new Folders(Own, Shared), Folders.Open(Own, Shared, DataHome.Me, Now));
                Assert.All(Directory.GetFiles(Shared, "*", SearchOption.AllDirectories), file => Assert.True(CanRead(file), file));
                SafeFile.Write(settings, "of carl"u8.ToArray());
                break;
            case "anna reads carl":
                Assert.Equal("of carl", File.ReadAllText(settings));
                SafeFile.Write(settings, "of anna again"u8.ToArray());
                SayRights("before carl goes");
                DataHome.Allow(Shared, [DataHome.Me, IdOf("ben")]);
                Folders.KeepOnly(Shared, [DataHome.Me, IdOf("ben")]);
                SayRights("after carl went");
                break;
            case "carl looks in":
                Assert.Null(DataHome.People(Shared));
                Assert.ThrowsAny<UnauthorizedAccessException>(() => Directory.GetFiles(Shared));
                Assert.ThrowsAny<UnauthorizedAccessException>(() => File.ReadAllText(settings));
                Assert.ThrowsAny<Exception>(() => DataHome.Allow(Shared, [DataHome.Me]));
                Assert.ThrowsAny<Exception>(() => Directory.Move(Shared, Shared + " of carl"));
                Assert.Empty(new[] { settings, settings + ".bak" }.Where(LetsMeInAgain).ToList());
                break;
            case "ben shuts anna out":
                Assert.Equal("of anna again", File.ReadAllText(settings));
                DataHome.Allow(Shared, [DataHome.Me]);
                Folders.KeepOnly(Shared, [DataHome.Me]);
                SayRights("after anna was shut out");
                Assert.Equal([DataHome.Me], DataHome.People(Shared)!);
                Assert.Equal([DataHome.Me], Folders.UsersOf(Shared));
                break;
            case "anna is out":
                Assert.Null(DataHome.People(Shared));
                foreach (var file in new[] { settings, settings + ".bak", Path.Combine(Shared, "knowledge", "pace.json") }) Assert.False(CanRead(file), file);
                // She made the folder. That gives her no right any more.
                Assert.ThrowsAny<Exception>(() => DataHome.Allow(Shared, [DataHome.Me]));
                var folders = Folders.Open(Own, Shared, DataHome.Me, Now);
                Assert.Equal(Own, folders.Data);
                Assert.Contains("closed to you", folders.Problem);
                Assert.Equal("of anna", File.ReadAllText(Path.Combine(Own, "settings.json")));
                Assert.Empty(new[] { settings, settings + ".bak", Path.Combine(Shared, "knowledge"), Path.Combine(Shared, "knowledge", "pace.json") }.Where(LetsMeInAgain).ToList());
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
