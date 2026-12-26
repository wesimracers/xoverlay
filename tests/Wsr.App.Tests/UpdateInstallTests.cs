using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.Core.Settings;
using Wsr.Core.Update;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>The program's place in Windows, with names of its own so that a real installation on this PC is not touched.</summary>
public sealed class UpdateInstallTests : IDisposable
{
    private const string Name = "wesimracers test";
    private readonly string _root = Directory.CreateTempSubdirectory("wsr-install").FullName;
    private readonly string _stranger = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory.Replace(Path.Combine("tests", "Wsr.App.Tests"), Path.Combine("tools", "Wsr.Strangers"), StringComparison.Ordinal), "Wsr.Strangers.exe"));
    private readonly Installation _place;

    public UpdateInstallTests() => _place = new Installation(Path.Combine(_root, "program"), Name);

    private static string Link => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{Name}.lnk");

    private static object? Entry(string value) => Registry.GetValue($@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\{Name}", value, null);

    private static object? AtSignIn => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run", Name, null);

    private string Downloaded(string content)
    {
        var file = Path.Combine(_root, "download.exe");
        File.WriteAllText(file, content);
        return file;
    }

    [Fact]
    public void What_is_installed_can_be_found_updated_and_removed_without_a_trace()
    {
        Assert.Null(_place.Version);
        _place.Put(Downloaded("one"), new Version(1, 3, 4));
        Assert.Equal((new Version(1, 3, 4), true, "1.3.4", $"\"{_place.Program}\" --uninstall"), (_place.Version, File.Exists(Link), Entry("DisplayVersion"), Entry("UninstallString")));
        Assert.False(_place.StartsWithWindows);
        _place.StartWithWindows(true, @"C:\somewhere else.exe");
        Assert.Equal((true, $"\"{_place.Program}\" --background"), (_place.StartsWithWindows, AtSignIn));
        // The Task Manager writes it like this when somebody switches it off there.
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", Name, new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 });
        Assert.False(_place.StartsWithWindows);
        _place.StartWithWindows(true, "");
        Assert.True(_place.StartsWithWindows);
        _place.Put(Downloaded("two"), new Version(1, 4, 0));
        Assert.Equal((new Version(1, 4, 0), "two", "one"), (_place.Version, File.ReadAllText(_place.Program), File.ReadAllText(new ProgramFile(_place.Program).Previous)));
        var foreign = Path.Combine(_root, "program", "notes of the user.txt");
        File.WriteAllText(foreign, "mine");
        _place.Remove();
        Assert.Equal((null, false, null, null), (_place.Version, File.Exists(Link), Entry("DisplayName"), AtSignIn));
        Assert.Equal([foreign], Directory.GetFileSystemEntries(Path.Combine(_root, "program")));
    }

    [Fact]
    public void A_program_changes_its_place_while_it_runs_and_back_again()
    {
        var program = new ProgramFile(Path.Combine(_root, "wesimracers.exe"));
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(_stranger)!, "Wsr.Strangers.*")) File.Copy(file, Path.Combine(_root, Path.GetFileName(file)));
        File.Copy(_stranger, program.Path);
        using var running = Process.Start(program.Path, "popup 20");
        try
        {
            // This one looks for its own file when it starts. Moved before that, it would only complain and end.
            for (var tries = 0; tries < 500 && running.MainWindowHandle == 0; tries++)
            {
                Thread.Sleep(20);
                running.Refresh();
            }
            for (var round = 0; round < 5; round++)
            {
                File.WriteAllText(program.Next, "new");
                program.TakeNext();
                Assert.Equal("new", File.ReadAllText(program.Path));
                program.TakePrevious(keep: true);
                Assert.Equal(new FileInfo(_stranger).Length, new FileInfo(program.Path).Length);
            }
            Assert.False(running.HasExited);
        }
        finally
        {
            running.Kill();
            running.WaitForExit();
        }
    }

    [Fact]
    public void A_shared_folder_lets_in_exactly_the_people_who_were_chosen_and_our_files_work_in_it()
    {
        var folder = Path.Combine(_root, "wesimracers");
        var me = WindowsIdentity.GetCurrent().User!.Value;
        var somebody = me[..(me.LastIndexOf('-') + 1)] + "4711";
        Assert.Null(DataHome.People(folder));
        DataHome.Allow(folder, [me, somebody]);
        Assert.Equal(new[] { me, somebody }.Order(), DataHome.People(folder)!.Order());
        // Twice: the second one exchanges a file that is there already.
        foreach (var text in new[] { "one"u8.ToArray(), "two"u8.ToArray() }) SafeFile.Write(Path.Combine(folder, "knowledge", "settings.json"), text);
        Assert.Equal("two", File.ReadAllText(Path.Combine(folder, "knowledge", "settings.json")));
        // Somebody else has written it. Whoever has made a file may change its list at any time, so it must not stay his.
        var by = new FileSecurity();
        by.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        new FileInfo(Path.Combine(folder, "knowledge", "settings.json")).SetAccessControl(by);
        // A link in there leads to something that was never shared: its own list stays as it is.
        var diary = Directory.CreateDirectory(Path.Combine(_root, "diary"));
        DataHome.Allow(diary.FullName, [me]);
        Directory.CreateSymbolicLink(Path.Combine(folder, "knowledge", "way out"), _root);
        DataHome.Allow(folder, [me]);
        Assert.Equal([me], DataHome.People(folder)!);
        Assert.True(diary.GetAccessControl().AreAccessRulesProtected);
        // Windows gives an exchanged file the list of the one before for itself, so it would still be open to somebody who has to go.
        foreach (var file in new DirectoryInfo(Path.Combine(folder, "knowledge")).GetFiles())
        {
            var rights = file.GetAccessControl();
            Assert.DoesNotContain(somebody, rights.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Select(rule => rule.IdentityReference.Value));
            Assert.Equal(me, rights.GetOwner(typeof(SecurityIdentifier))!.Value);
        }
        // A list with a group in it is not ours: "Everyone" would be in, and the page has only switches for people.
        DataHome.Allow(folder, [me, "S-1-1-0"]);
        Assert.Null(DataHome.People(folder));
        DataHome.Allow(folder, [me]);
        // Whoever leads us to another folder could change it later.
        var elsewhere = Path.Combine(_root, "link");
        Directory.CreateSymbolicLink(elsewhere, folder);
        Assert.Null(DataHome.People(elsewhere));
        Assert.True(Folders.Leave(folder, me));
        Assert.Equal((false, true), (Directory.Exists(folder), diary.Exists));
    }

    /// <summary>He has typed in their code once, and then they have switched him off. Windows does not even tell him any more when a file in there was written.</summary>
    [Fact]
    public void Whoever_was_let_go_by_the_others_has_his_own_keys_again_and_his_app_goes_on()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "wesimracers"));
        var (own, theirs) = (new MemorySecrets(), new MemorySecrets());
        theirs.Write("openai", "sk-theirs");
        var logins = new SharedLogins(own, folder.FullName, ["openai"]);
        Assert.True(logins.Join(new SharedLogins(theirs, folder.FullName, ["openai"]).Start()));
        own.Write("openai", "sk-own");
        Assert.Equal("sk-theirs", logins.Read("openai"));
        var settings = new SettingsStore(folder.FullName);
        var rights = folder.GetAccessControl();
        var closed = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Deny);
        rights.AddAccessRule(closed);
        folder.SetAccessControl(rights);
        try
        {
            // Nothing is closed to an administrator whose shell uses the rights of a backup, as Git Bash does.
            if (logins.Found) return;
            Assert.Equal(("sk-own", "", null), (logins.Read("openai"), logins.Problem, logins.Code));
            settings.ReloadIfNewer();
        }
        finally
        {
            rights.RemoveAccessRule(closed);
            folder.SetAccessControl(rights);
        }
    }

    [Fact]
    public void Windows_answers_what_the_checks_and_the_crash_report_ask()
    {
        DoctorService.PowerNow();
        DoctorService.MicrophoneIsBlocked();
        Assert.Null(WindowsLog.LastCrash("no such program.exe", DateTimeOffset.Now.AddHours(-1)));
        Assert.Equal([], Programs.Running(["no such program"]));
        using var self = Process.GetCurrentProcess();
        Assert.Equal([self.ProcessName], Programs.Running(["no such program", self.ProcessName]));
        Assert.All(DataHome.FindUsers(), user => Assert.NotEqual("", user.Name));
    }

    [Fact]
    public void Windows_itself_accepts_our_signature_and_no_other()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256), other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var news = new UpdateNews(new Version(1, 4, 0), default, default, new Version(10, 0), UpdateNews.Downloads + "x", 1, new string('0', 64), []);
        var list = JsonSerializer.SerializeToUtf8Bytes(news, UpdateJson.Default.UpdateNews);
        var trust = new UpdateSeal([Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())], BCrypt.Fits);
        var file = UpdateSeal.Close(key, list);
        Assert.Equal(news.Version, trust.Open(file)?.Version);
        Assert.Null(trust.Open([.. file, (byte)' ']));
        Assert.Null(trust.Open(UpdateSeal.Close(other, list)));
        Assert.Null(trust.Open([.. Encoding.ASCII.GetBytes(Convert.ToBase64String(new byte[64])), (byte)'\n', .. list]));
    }

    [Fact]
    public void An_end_without_a_goodbye_is_only_told_when_somebody_knows_why()
    {
        var first = new CrashWatch(_root, "1.4.0");
        first.Begin();
        first.Fell(new InvalidOperationException("private words"));
        var second = new CrashWatch(_root, "1.4.0");
        second.Begin();
        Assert.StartsWith("InvalidOperationException", second.Last!.Kind);
        Assert.DoesNotContain("private", File.ReadAllText(Path.Combine(_root, "crash.json")));
        second.Forget();
        second.End();
        var third = new CrashWatch(_root, "1.4.0");
        third.Begin();
        Assert.Null(third.Last);
        Assert.Equal(["running"], Directory.GetFiles(_root).Select(Path.GetFileName));
    }

    public void Dispose()
    {
        _place.Remove();
        Directory.Delete(_root, recursive: true);
    }
}
