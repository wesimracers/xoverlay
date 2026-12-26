using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wsr.Core.Backup;
using Wsr.Core.Buttons;
using Wsr.Core.Knowledge;
using Wsr.Core.Scripts;
using Wsr.Core.Settings;
using Wsr.Core.Shops;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>"All app settings into one file settings.json and all credentials at credentials.json, very simple for the user to back up and restore, even without a Google Drive account."</summary>
public sealed class TwoFilesTests : BackupRig
{
    /// <summary>Windows on one PC: what it has locked it opens itself, and no other one.</summary>
    private sealed class Pcs(string name) : IPcLock
    {
        public byte[] Lock(ReadOnlySpan<byte> plain, ReadOnlySpan<byte> purpose) => [.. Encoding.UTF8.GetBytes(name + "|" + Encoding.UTF8.GetString(purpose) + "|"), .. Turned(plain)];
        public byte[]? Unlock(ReadOnlySpan<byte> locked, ReadOnlySpan<byte> purpose) =>
            Encoding.UTF8.GetBytes(name + "|" + Encoding.UTF8.GetString(purpose) + "|") is var head && locked.StartsWith(head) ? Turned(locked[head.Length..]) : null;
        private static byte[] Turned(ReadOnlySpan<byte> bytes)
        {
            var turned = bytes.ToArray();
            for (var i = 0; i < turned.Length; i++) turned[i] ^= 0x5A;
            return turned;
        }
    }

    private string Own(string pc = "pc") => Directory.CreateDirectory(Path.Combine(_folder, pc, "own")).FullName;

    /// <summary>A PC with this app: its window saves once per second, here when a test says so.</summary>
    private sealed class App
    {
        public App(string root, string windows, StandingClock clock, bool isShared = false)
        {
            var places = new Places(root, isShared);
            (Own, Data) = (Directory.CreateDirectory(places.Of("own")!).FullName, Directory.CreateDirectory(places.Of("data")!).FullName);
            BackupDesk.Finish(Own, places);
            BackupDesk.TakeByHand(Own, Data);
            Whole = new WholeSettings(Own, Data);
            Store = new SettingsStore(Data, Whole);
            Keys = new CredentialFile(Own, new Pcs(windows));
            Desk = new BackupDesk(new BackupSurroundings
            {
                Own = Own, Places = places, Secrets = Keys, Credentials = Keys, Settings = Store.Whole, GameRuns = static () => false, Running = static _ => [], Web = new FakeWeb(), Time = clock, Pc = windows, Mark = static () => "7K2Q",
            });
        }
        public string Own { get; }
        public string Data { get; }
        public WholeSettings Whole { get; }
        public SettingsStore Store { get; }
        public CredentialFile Keys { get; }
        public BackupDesk Desk { get; }
        public JsonObject File => JsonNode.Parse(System.IO.File.ReadAllBytes(Whole.File))!.AsObject();
    }

    private App Start(string pc = "pc", string? windows = null, bool isShared = false) => new(Path.Combine(_folder, pc), windows ?? pc, _clock, isShared);

    /// <summary>A driver who has set all sorts of things on the old PC.</summary>
    private App Used(bool isShared = false)
    {
        var app = Start(isShared: isShared);
        app.Store.Master.Race.FuelLaps = 7;
        app.Store.Master.General.FirstRunDone = true;
        app.Store.Master.Buttons.Always.Add(new Mapping { Input = "Key:F13", Action = new ButtonAction { Kind = ActionKind.Launch, Path = "C:/tools/his.exe" } });
        app.Store.Commit();
        new ScriptBook { Entries = [new ScriptEntry { Id = "a1", Name = "Lights", File = "{documents}/lights.ps1" }] }.Save(app.Own);
        new SorterBook { Wish = SortWish.Yes, CarWords = { ["gng:pcup"] = "porsche992cup" }, Seen = new() { ["old.sto"] = "1" }, LastId = 41 }.Save(app.Own);
        new DriverBook(Path.Combine(app.Own, DriverBook.FileName)).Write("I brake with the left foot");
        SafeFile.Write(Path.Combine(app.Own, AiBook.Folder, AiBook.FileName), "# Mine\nTalk about tyres."u8);
        File.WriteAllText(Path.Combine(app.Data, "drivers.json"), """[{"DriverId":7,"Name":"Somebody","Note":"careful"}]""");
        app.Keys.Write("anthropic", "sk-anna-1");
        app.Keys.Write("twitch", "renews itself 1");
        app.Store.Flush();
        return app;
    }

    private static Mapping? HisButton(App app) => app.Store.Current.Buttons.Always.Find(static one => one.Input == "Key:F13");

    // ---- settings.json ----

    [Fact]
    public void Everything_that_he_has_chosen_stands_in_the_one_file()
    {
        var app = Used();
        var own = app.File["own"]!;
        Assert.Equal(["scripts", "shops", "markedDrivers", "engineerShallKnow", "textForTheAi"], own.AsObject().Select(static one => one.Key));
        Assert.Equal("Lights", (string?)own["scripts"]!["entries"]![0]!["name"]);
        Assert.Equal(["Wish", "CarWords", "TrackWords", "NewCars"], own["shops"]!.AsObject().Select(static one => one.Key));
        Assert.Contains("I brake with the left foot", (string?)own["engineerShallKnow"], StringComparison.Ordinal);
        Assert.Equal("# Mine\nTalk about tyres.", (string?)own["textForTheAi"]);
        // The app reads it as ever, and no key is in it.
        Assert.Equal(7, new SettingsStore(app.Data).Current.Race.FuelLaps);
        Assert.DoesNotContain("sk-anna", File.ReadAllText(app.Whole.File), StringComparison.Ordinal);

        // A change on the page Backup or in a script is there too, soon after. The text of the app itself is no choice of his.
        app.Desk.Choose(BackupTo.Folder, Directory.CreateDirectory(Shelf).FullName);
        File.Delete(Path.Combine(app.Own, AiBook.Folder, AiBook.FileName));
        new AiBook(Path.Combine(app.Own, AiBook.Folder)).Prepare();
        var again = Start();
        again.Store.Flush();
        own = again.File["own"]!;
        Assert.Equal((Shelf, null), ((string?)own["backup"]!["folder"], own["textForTheAi"]));
        Assert.Null(own["backup"]!["kept"]);
    }

    [Fact]
    public void Nothing_is_written_while_nothing_changes_and_an_undo_is_still_there()
    {
        var app = Used();
        app.Store.Master.Race.FuelLaps = 8;
        app.Store.Commit();
        app.Store.Flush();
        var before = File.GetLastWriteTimeUtc(app.Whole.File);
        Assert.False(app.Whole.HasNews());
        app.Store.Flush();
        Assert.Equal(before, File.GetLastWriteTimeUtc(app.Whole.File));
        // The file is newer than what the settings know of it, because something else has come into it: that is no change of the settings.
        File.SetLastWriteTimeUtc(app.Whole.File, before.AddMinutes(1));
        app.Store.ReloadIfNewer();
        app.Store.Undo();
        Assert.Equal(7, app.Store.Current.Race.FuelLaps);
    }

    [Fact]
    public void A_start_of_the_app_takes_nothing_over_that_it_has_written_itself()
    {
        var app = Used();
        // He deletes a script on the page, and the app ends before the file is new.
        new ScriptBook().Save(app.Own);
        Start();
        Assert.Empty(ScriptBook.Load(app.Own).Entries);
    }

    // ---- by hand ----

    /// <summary>Two files on a stick, a new PC, and nothing but copy and paste.</summary>
    [Fact]
    public void Copied_by_hand_they_bring_everything_to_a_new_pc()
    {
        var old = Used();
        var code = old.Desk.View.Code is { Length: > 0 } shown ? shown : SpareCode.Shown(old.Keys.Read(CredentialFile.CodeName)!);
        var own = Own("new");
        File.Copy(old.Whole.File, Path.Combine(own, "settings.json"));
        File.Copy(Path.Combine(old.Own, "credentials.json"), Path.Combine(own, "credentials.json"));

        var app = Start("new");
        Assert.Equal(7, app.Store.Current.Race.FuelLaps);
        Assert.Equal("Lights", Assert.Single(ScriptBook.Load(own).Entries).Name);
        Assert.Equal((SortWish.Yes, "porsche992cup"), (SorterBook.Load(own).Wish, SorterBook.Load(own).CarWords["gng:pcup"]));
        Assert.Contains("Somebody", File.ReadAllText(Path.Combine(own, "drivers.json")), StringComparison.Ordinal);
        // What can start a program, or goes into every talk with an AI, waits for his yes: somebody could have given him that file.
        Assert.True(HisButton(app)!.Action.Asks);
        Assert.Equal(["I brake with the left foot"], new DriverBook(Path.Combine(own, DriverBook.FileName)).Waiting);
        Assert.Contains("Talk about tyres", new AiBook(Path.Combine(own, AiBook.Folder)).Waiting, StringComparison.Ordinal);

        // The keys wait for the code of the old PC. The app may write down something of its own until then.
        Assert.Equal((true, null), (app.Keys.WantsCode, app.Keys.Read("anthropic")));
        app.Keys.Write("web", "made here");
        Assert.False(app.Desk.EnterCode("AAAAA-AAAAA-AAAAA-AAAAA-AAAAA"));
        Assert.True(app.Desk.EnterCode(code.ToLowerInvariant()));
        Assert.Equal(("sk-anna-1", "renews itself 1", "made here", false), (app.Keys.Read("anthropic"), app.Keys.Read("twitch"), app.Keys.Read("web"), app.Keys.WantsCode));
        // From now on this PC opens them by itself.
        Assert.Equal(("sk-anna-1", ""), (new CredentialFile(own, new Pcs("new")).Read("anthropic"), new CredentialFile(own, new Pcs("new")).Problem));
        // And the next start finds nothing new.
        new ScriptBook().Save(own);
        app.Store.Flush(last: true);
        Start("new");
        Assert.Empty(ScriptBook.Load(own).Entries);
    }

    /// <summary>Whoever shares his settings has them elsewhere. The complete file in his own folder is a copy, and counts when he has put another one there.</summary>
    [Fact]
    public void With_shared_settings_his_own_folder_has_the_complete_file_too()
    {
        var app = Used(isShared: true);
        Assert.NotEqual(app.Own, app.Data);
        Assert.Null(JsonNode.Parse(File.ReadAllBytes(Path.Combine(app.Data, "settings.json")))!["own"]);
        Assert.Equal(("Lights", 7), ((string?)app.File["own"]!["scripts"]!["entries"]![0]!["name"], (int)app.File["race"]!["fuelLaps"]!));
        // Another Windows user has changed something: the copy follows.
        var other = new SettingsStore(app.Data);
        other.Master.Race.FuelLaps = 9;
        other.Commit();
        File.SetLastWriteTimeUtc(Path.Combine(app.Data, "settings.json"), DateTime.UtcNow.AddMinutes(-1));
        other.Flush();
        File.SetLastWriteTimeUtc(Path.Combine(app.Data, "settings.json"), DateTime.UtcNow.AddMinutes(1));
        app.Store.ReloadIfNewer();
        app.Store.Flush();
        Assert.Equal(9, (int)app.File["race"]!["fuelLaps"]!);

        var his = app.File;
        his["race"]!["fuelLaps"] = 3;
        File.WriteAllText(app.Whole.File, his.ToJsonString());
        Assert.Equal(3, Start(isShared: true).Store.Current.Race.FuelLaps);
        Assert.Equal(3, new SettingsStore(app.Data).Current.Race.FuelLaps);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{ \"own\": 5 }")]
    [InlineData("{ \"own\": { \"scripts\": 7, \"shops\": \"x\", \"engineerShallKnow\": [1], \"markedDrivers\": { }, \"backup\": [ ] } }")]
    [InlineData("{ // his own words\n \"race\": { \"fuelLaps\": 4, }, \"own\": { \"scripts\": { \"entries\": null } } }")]
    public void Whatever_lies_there_the_app_starts(string file)
    {
        File.WriteAllText(Path.Combine(Own(), "settings.json"), file);
        var app = Start();
        app.Store.Flush(last: true);
        Assert.Empty(ScriptBook.Load(app.Own).Entries);
        Start();
    }

    // ---- with the buttons ----

    [Fact]
    public async Task With_two_buttons_they_go_to_a_stick_and_come_back_and_can_be_taken_back()
    {
        var old = Used();
        var stick = Directory.CreateDirectory(Path.Combine(_folder, "stick")).FullName;
        var (folder, trouble) = old.Desk.SaveTwo(stick);
        Assert.Equal((Path.Combine(stick, "wesimracers 2026-12-26"), ""), (folder, trouble));
        Assert.Equal(["credentials.json", "settings.json"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
        // A second one on this day does not take the place of the first.
        Assert.NotEqual(folder, old.Desk.SaveTwo(stick).Folder);
        foreach (var name in new[] { "credentials.json", "settings.json" }) Assert.DoesNotContain("sk-anna-1", File.ReadAllText(Path.Combine(folder, name)), StringComparison.Ordinal);
        Assert.Contains("\"anthropic\"", File.ReadAllText(Path.Combine(folder, "credentials.json")), StringComparison.Ordinal);

        var app = Start("new");
        app.Store.Master.Race.FuelLaps = 2;
        app.Store.Commit();
        app.Store.Flush();
        app.Keys.Write("anthropic", "sk-of-the-new-one");
        app.Keys.Write("twitch", "renewed here");
        // He has chosen the stick itself, and the code is asked for before anything changes.
        app.Desk.BringTwo(stick);
        var view = await Done(app.Desk);
        Assert.StartsWith(Path.Combine(stick, "wesimracers 2026-12-26"), view.AsksCodeFor, StringComparison.Ordinal);
        Assert.Equal(("sk-of-the-new-one", false), (app.Keys.Read("anthropic"), view.WantsStart));
        app.Desk.BringTwo(view.AsksCodeFor, "AAAAA-AAAAA-AAAAA-AAAAA-AAAAA");
        Assert.Contains("does not open", (await Done(app.Desk)).Trouble, StringComparison.Ordinal);
        app.Desk.BringTwo(app.Desk.View.AsksCodeFor, SpareCode.Shown(old.Keys.Read(CredentialFile.CodeName)!));
        view = await Done(app.Desk);
        Assert.Equal(("", "", true), (view.Trouble, view.AsksCodeFor, view.WantsStart));
        // A key that lasts comes back. A sign-in that renews itself is newer here.
        Assert.Equal(("sk-anna-1", "renewed here"), (app.Keys.Read("anthropic"), app.Keys.Read("twitch")));

        app = Start("new");
        Assert.Equal((7, "Lights"), (app.Store.Current.Race.FuelLaps, Assert.Single(ScriptBook.Load(app.Own).Entries).Name));
        Assert.True(HisButton(app)!.Action.Asks);
        app.Store.Flush();
        app.Desk.TakeBack();
        Assert.Equal("", (await Done(app.Desk)).Trouble);
        Assert.Equal("sk-of-the-new-one", app.Keys.Read("anthropic"));
        app = Start("new");
        Assert.Equal((2, 0), (app.Store.Current.Race.FuelLaps, ScriptBook.Load(app.Own).Entries.Count));
        Assert.Null(HisButton(app));
    }

    [Fact]
    public async Task On_the_same_pc_no_code_is_needed_and_what_the_app_remembers_stays()
    {
        var app = Used();
        var (folder, _) = app.Desk.SaveTwo(_folder);
        app.Store.Master.Race.FuelLaps = 1;
        app.Store.Commit();
        app.Store.Flush();
        new SorterBook { Wish = SortWish.No, Seen = new() { ["newer.sto"] = "2" }, LastId = 55 }.Save(app.Own);
        app.Desk.BringTwo(folder);
        Assert.Equal(("", "", true), ((await Done(app.Desk)) is var view ? (view.Trouble, view.AsksCodeFor, view.WantsStart) : default));
        app = Start();
        var shops = SorterBook.Load(app.Own);
        Assert.Equal((7, SortWish.Yes, 55L, "newer.sto"), (app.Store.Current.Race.FuelLaps, shops.Wish, shops.LastId, shops.Seen!.Keys.Single()));
    }

    [Fact]
    public async Task Another_file_of_that_name_changes_nothing()
    {
        var app = Used();
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "other")).FullName;
        app.Desk.BringTwo(folder);
        Assert.Contains("There is no settings.json", (await Done(app.Desk)).Trouble, StringComparison.Ordinal);
        foreach (var other in new[] { "{", "[]", "{ \"theme\": \"dark\" }" })
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"), other);
            app.Desk.BringTwo(folder);
            var view = await Done(app.Desk);
            Assert.Equal((true, false), (view.Trouble.Contains("not one of wesimracers", StringComparison.Ordinal), view.WantsStart));
        }
        File.Delete(Path.Combine(folder, "settings.json"));
        File.WriteAllText(Path.Combine(folder, "credentials.json"), "{ }");
        app.Desk.BringTwo(folder);
        Assert.Equal(folder, (await Done(app.Desk)).AsksCodeFor);
    }

    /// <summary>Somebody gives his settings away, and in them his backup goes to a folder in his own network.</summary>
    [Theory]
    [InlineData(@"\\\\somebody\\share", false)]
    [InlineData("//somebody/share", false)]
    [InlineData("DISK", true)]
    public async Task Files_of_others_do_not_say_where_his_backup_goes_into_the_network(string place, bool isTaken)
    {
        var app = Start();
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "gift")).FullName;
        // As it stands in a file: every backslash twice.
        var disk = Directory.CreateDirectory(Shelf).FullName.Replace(@"\", @"\\", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(folder, "settings.json"), $$"""{ "general": { }, "overlays": { }, "own": { "backup": { "to": 1, "folder": "{{place.Replace("DISK", disk, StringComparison.Ordinal)}}", "without": ["obs"] } } }""");
        app.Desk.BringTwo(folder);
        Assert.Equal("", (await Done(app.Desk)).Trouble);
        Assert.Equal(isTaken ? BackupTo.Folder : BackupTo.Nowhere, app.Desk.View.To);
        Assert.Equal(["obs"], BackupBook.Load(app.Own).Without);
    }

    // ---- credentials.json ----

    [Fact]
    public void The_old_file_of_keys_becomes_the_new_one_and_goes()
    {
        var (own, pc) = (Own(), new Pcs("pc"));
        var old = Path.Combine(own, "secrets.dat");
        File.WriteAllBytes(old, pc.Lock(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string> { ["openai"] = "sk-1", ["backup-code"] = "7KQF29M2XA0C4TDRW8HE5BNJ3" }), "wesimracers logins 1"u8));
        var keys = new CredentialFile(own, pc);
        Assert.Equal(("sk-1", "7KQF29M2XA0C4TDRW8HE5BNJ3", ""), (keys.Read("openai"), keys.Read("backup-code"), keys.Problem));
        Assert.False(File.Exists(old));
        Assert.Equal("sk-1", new CredentialFile(own, pc).Read("openai"));
        // One of another PC stays where it is, and he is told.
        File.Delete(Path.Combine(own, "credentials.json"));
        File.WriteAllBytes(old, new Pcs("other").Lock("{}"u8, "wesimracers logins 1"u8));
        Assert.Contains("sign in again", new CredentialFile(own, pc).Problem, StringComparison.Ordinal);
        Assert.True(File.Exists(old));
    }

    [Fact]
    public void In_the_file_only_the_names_can_be_read()
    {
        var keys = new CredentialFile(Own(), new Pcs("pc"));
        keys.Write("anthropic", "sk-anna-1");
        var file = JsonNode.Parse(File.ReadAllText(Path.Combine(Own(), "credentials.json")))!;
        Assert.Equal(["about", "holds", "opensHere", "opensWithYourCode", "locked"], file.AsObject().Select(static one => one.Key));
        Assert.Equal("anthropic", (string?)file["holds"]!.AsArray().Single());
        var code = keys.Read(CredentialFile.CodeName)!;
        Assert.DoesNotContain(code, file.ToJsonString(), StringComparison.Ordinal);
        // Every place in it is under the seal: one changed letter, and it opens no more, with nothing of it taken over.
        foreach (var part in new[] { "opensWithYourCode", "locked" })
        {
            var other = JsonNode.Parse(file.ToJsonString())!;
            var bytes = Convert.FromBase64String((string)other[part]!);
            bytes[^1] ^= 1;
            other[part] = Convert.ToBase64String(bytes);
            Assert.Null(keys.Read(Encoding.UTF8.GetBytes(other.ToJsonString()), code));
        }
        Assert.Equal("sk-anna-1", keys.Read(Encoding.UTF8.GetBytes(file.ToJsonString()), code)!["anthropic"]);
        Assert.Null(keys.Read("{ \"opensHere\": \"!!\", \"opensWithYourCode\": \"!!\", \"locked\": \"!!\" }"u8.ToArray(), code));
    }

    /// <summary>His code changes when he brings back the backup of another PC. Then the file opens with that one, and no more with the old one.</summary>
    [Fact]
    public void With_another_code_the_file_opens_with_that_one()
    {
        var keys = new CredentialFile(Own(), new Pcs("pc"));
        keys.Write("anthropic", "sk-anna-1");
        var (before, now) = (keys.Read(CredentialFile.CodeName)!, SpareCode.New());
        keys.Write(CredentialFile.CodeName, now);
        var file = File.ReadAllBytes(Path.Combine(Own(), "credentials.json"));
        Assert.Null(keys.Read(file, before));
        Assert.Equal("sk-anna-1", keys.Read(file, now)!["anthropic"]);
    }

    [Fact]
    public void He_may_leave_the_keys_of_the_other_pc_and_sign_in_again()
    {
        new CredentialFile(Own("other"), new Pcs("other")).Write("anthropic", "sk-1");
        File.Copy(Path.Combine(Own("other"), "credentials.json"), Path.Combine(Own(), "credentials.json"));
        var keys = new CredentialFile(Own(), new Pcs("pc"));
        Assert.Contains("Type in your code", keys.Problem, StringComparison.Ordinal);
        keys.Write("anthropic", "sk-new");
        Assert.True(keys.WantsCode);
        keys.Forget();
        Assert.Equal((false, ""), (keys.WantsCode, keys.Problem));
        var again = new CredentialFile(Own(), new Pcs("pc"));
        Assert.Equal((false, "sk-new"), (again.WantsCode, again.Read("anthropic")));
        // It is not lost.
        Assert.Single(Directory.GetFiles(Own(), "*of-another-pc*"));
    }
}
