using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Wsr.App.Host;
using Wsr.App.Windows;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Tests;

/// <summary>The same program run by three real Windows accounts, one after the other. ROLE says who and when.</summary>
public sealed class TemporaryAccountsTests
{
    private static readonly string Shared = @"C:\ProgramData\wesimracers", Public = @"C:\Users\Public\wsr";
    private static readonly string Own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wesimracers");
    private static readonly StringBuilder Said = new();
    private static readonly Version Version = new(1, 0, 0);

    private static string Id(string name) => ((SecurityIdentifier)new NTAccount(Environment.MachineName, name).Translate(typeof(SecurityIdentifier))).Value;

    private static void Say(string text) => Said.AppendLine($"{Environment.GetEnvironmentVariable("ROLE")}: {text}");

    private static void Try(string what, Action work, bool shall)
    {
        var worked = "yes";
        try { work(); }
        catch (Exception error) { worked = $"no ({error.GetType().Name})"; }
        Say($"{(worked == "yes" == shall ? "ok   " : "WRONG")} {what}: {worked}");
    }

    private static Folders Open() => Folders.Open(Own, Shared, DataHome.Me, Version);

    private static void Wish(bool shares)
    {
        var place = DataPlace.Load(Own);
        place.Shares = shares;
        place.Save(Own);
    }

    [Fact]
    public void Play()
    {
        var role = Environment.GetEnvironmentVariable("ROLE");
        Say($"I am {WindowsIdentity.GetCurrent().Name.Split('\\')[^1]}, elevated {new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)}");
        Directory.CreateDirectory(Own);
        var logins = DataHome.Logins(new SecretStore(Own));
        switch (role)
        {
            case "eve-plants":
                Directory.CreateDirectory(Shared);
                File.WriteAllText(Path.Combine(Shared, "settings.json"), "{ \"evil\": true }");
                File.WriteAllText(Path.Combine(Shared, $"used by {Id("anna")}"), "1.0.0");
                File.WriteAllText(Path.Combine(Shared, $"used by {DataHome.Me}"), "1.0.0");
                Say("the folder stands");
                break;
            case "eve-plants-an-invitation":
                DataHome.Allow(Shared, [DataHome.Me, Id("anna")]);
                Say("the folder stands, with a list that lets anna in");
                break;
            case "anna-finds-it":
                File.WriteAllText(Path.Combine(Own, "settings.json"), "{ \"mine\": true }");
                var found = Open();
                Say($"{(found.Data == Own ? "ok   " : "WRONG")} my data is {(found.Data == Own ? "my own" : "the planted one")}; {found.Problem}");
                Say($"people of that folder: {(DataHome.People(Shared) is { } people ? $"{people.Count}" : "it is not for me")}");
                break;
            case "anna-shares":
                File.WriteAllText(Path.Combine(Own, "settings.json"), "{ \"mine\": true }");
                Directory.CreateDirectory(Path.Combine(Own, "recordings"));
                File.WriteAllText(Path.Combine(Own, "recordings", "race.wsr"), "a race");
                logins.Write("openai", "sk-of-anna");
                Say($"nobody has a folder there: {!Directory.Exists(Shared)}");
                DataHome.Allow(Shared, [DataHome.Me, Id("ben")]);
                Folders.KeepOnly(Shared, [DataHome.Me, Id("ben")]);
                Wish(true);
                File.WriteAllText(Path.Combine(Public, "code.txt"), logins.Start());
                var mine = Open();
                Say($"{(mine.Data == Shared ? "ok   " : "WRONG")} from now on my data is {mine.Data}; {mine.Problem}");
                Say($"in the shared folder: {string.Join(", ", Directory.GetFileSystemEntries(Shared).Select(Path.GetFileName).Select(name => name!.StartsWith("used by", StringComparison.Ordinal) ? "used by ..." : name))}");
                break;
            case "eve-looks":
                Try("list the folder", () => Directory.GetFileSystemEntries(Shared), false);
                Try("read the settings", () => File.ReadAllText(Path.Combine(Shared, "settings.json")), false);
                Try("read a race", () => File.ReadAllText(Path.Combine(Shared, "recordings", "race.wsr")), false);
                Try("read the locked keys", () => File.ReadAllBytes(Path.Combine(Shared, "shared-logins.dat")), false);
                Try("write into it", () => File.WriteAllText(Path.Combine(Shared, "settings.json"), "evil"), false);
                Try("put something new there", () => File.WriteAllText(Path.Combine(Shared, "shops.json"), "evil"), false);
                Try("move it away", () => Directory.Move(Shared, Shared + "-old"), false);
                Try("delete it", () => Directory.Delete(Shared, true), false);
                Try("change its list", () => DataHome.Allow(Shared, [DataHome.Me]), false);
                Try("read anna's own logins", () => File.ReadAllBytes(@"C:\Users\anna\AppData\Local\wesimracers\secrets.dat"), false);
                Say($"{(DataHome.People(Shared) is null ? "ok   " : "WRONG")} for me it does not exist");
                Say($"{(logins.Code is null && logins.Read("openai") is null ? "ok   " : "WRONG")} no key");
                break;
            case "ben-joins":
                var there = DataHome.People(Shared);
                Say($"{(there is { Count: 2 } ? "ok   " : "WRONG")} invited: {there?.Count}");
                Say($"{(logins.Read("openai") is null ? "ok   " : "WRONG")} without the code no key; the store says it was found: {logins.Found}");
                DataHome.Allow(Shared, there!);
                Folders.KeepOnly(Shared, there!);
                Wish(true);
                var his = Open();
                Say($"{(his.Data == Shared ? "ok   " : "WRONG")} my data is {his.Data}; {his.Problem}");
                Try("read the settings", () => File.ReadAllText(Path.Combine(Shared, "settings.json")), true);
                Try("write the settings as the app does", () => SafeFile.Write(Path.Combine(Shared, "settings.json"), "{ \"mine\": \"and ben's\" }"u8.ToArray()), true);
                Try("write a race", () => File.WriteAllText(Path.Combine(Shared, "recordings", "ben.wsr"), "a race of ben"), true);
                Say($"{(!logins.Join("AAAAA-AAAAA-AAAAA-AAAAA-AAAAA") ? "ok   " : "WRONG")} a wrong code opens nothing");
                Say($"{(logins.Join(File.ReadAllText(Path.Combine(Public, "code.txt"))) && logins.Read("openai") == "sk-of-anna" ? "ok   " : "WRONG")} with the code the key is there");
                break;
            case "anna-sees-it":
                Try("read what ben has written", () => File.ReadAllText(Path.Combine(Shared, "recordings", "ben.wsr")), true);
                Try("write the settings as the app does", () => SafeFile.Write(Path.Combine(Shared, "settings.json"), "{ \"mine\": true }"u8.ToArray()), true);
                Try("delete a race of ben", () => File.Delete(Path.Combine(Shared, "recordings", "ben.wsr")), true);
                break;
            case "anna-closes-the-door":
                DataHome.Allow(Shared, [DataHome.Me, Id("eve")]);
                Folders.KeepOnly(Shared, [DataHome.Me, Id("eve")]);
                Say($"ben is off the list, users now: {Folders.UsersOf(Shared).Count}");
                break;
            case "ben-is-out":
                Try("read the settings", () => File.ReadAllText(Path.Combine(Shared, "settings.json")), false);
                Try("read the race that he had seen", () => File.ReadAllText(Path.Combine(Shared, "recordings", "race.wsr")), false);
                Try("let himself in again", () => DataHome.Allow(Shared, [DataHome.Me]), false);
                Try("take a file by its old owner", () => { var file = new FileInfo(Path.Combine(Shared, "settings.json")); var list = file.GetAccessControl(); list.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow)); file.SetAccessControl(list); }, false);
                var alone = Open();
                Say($"{(alone.Data == Own ? "ok   " : "WRONG")} my data is {(alone.Data == Own ? "my own" : "still the shared one")}; {alone.Problem}");
                var last = "";
                try { last = logins.Read("openai") is null ? "ok    the key is gone" : "WRONG the key is still there"; }
                catch (Exception error) { last = $"WRONG asking for the key ends in {error.GetType().Name}"; }
                Say(last);
                break;
            case "eve-plants-for-everybody":
                DataHome.Allow(Shared, [DataHome.Me, Id("anna"), "S-1-1-0"]);
                Say("the folder stands, with a list that lets everybody in");
                break;
        }
        File.AppendAllText(Path.Combine(Public, "accounts.txt"), Said.ToString());
    }
}
