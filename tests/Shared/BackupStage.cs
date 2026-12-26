using Wsr.Core.Backup;

namespace Wsr.Tests;

/// <summary>The backup in whatever state a test or a picture wants to see.</summary>
internal sealed class StandInBackup : IBackupDesk
{
    public BackupView View { get; set; } = new() { HasLooked = true, WantsClient = true };
    /// <summary>What the page has asked for.</summary>
    public List<string> Asked { get; } = [];
    public string SheetTrouble { get; set; } = "";

    public void Look() => Asked.Add("look");
    public void Choose(BackupTo to, string folder = "") => Asked.Add($"choose {to} {folder}".TrimEnd());
    public void AtTheEnd(bool on) => Asked.Add($"at the end {on}");
    public void Tick(string id, bool on) => Asked.Add($"{(on ? "with" : "without")} {id}");
    public void Add(string path, bool isFile = false) => Asked.Add($"add {(isFile ? "file " : "")}{path}");
    public void TakeOff(string id, bool withBackups) => Asked.Add($"take off {id}{(withBackups ? " with its backups" : "")}");
    public void PutBack(string id) => Asked.Add($"put back {id}");
    public void Agree(string id) => Asked.Add($"agree {id}");
    public void WithKeys(bool on) => Asked.Add($"keys {on}");
    public void KeepsCode() => Asked.Add("keeps the code");
    public string SaveSheet(string folder)
    {
        Asked.Add($"sheet {folder}");
        return SheetTrouble;
    }
    public string Home => "/data/own";
    public (string Folder, string Trouble) SaveTwo(string folder)
    {
        Asked.Add($"save two {folder}");
        return SheetTrouble.Length > 0 ? ("", SheetTrouble) : ($"{folder}/wesimracers 2026-12-26", "");
    }
    public void BringTwo(string folder, string code = "", bool withKeys = true) => Asked.Add($"bring two {folder} {code}{(withKeys ? "" : "without keys")}".TrimEnd());
    public string CodeThatFits { get; set; } = "";
    public bool EnterCode(string code)
    {
        Asked.Add($"enter {code}".TrimEnd());
        return code.Length == 0 || code == CodeThatFits;
    }
    public void SignIn(string clientFile = "") => Asked.Add($"sign in {clientFile}".TrimEnd());
    public void SignOut() => Asked.Add("sign out");
    public void BackUp() => Asked.Add("back up");
    public void Stop() => Asked.Add("stop");
    public void FindBackups() => Asked.Add("find");
    public void From(string pc) => Asked.Add($"from {pc}");
    public void Put(string name, string folder) => Asked.Add($"put {name} into {folder}");
    public void Pick(string name, DateTime? made) => Asked.Add(made is null ? $"leave {name}" : $"pick {name} {made:MM-dd HH:mm}");
    public void Open(string code) => Asked.Add($"open {code}");
    public void Compare() => Asked.Add("compare");
    public void BringBack() => Asked.Add("bring back");
    public void TakeBack() => Asked.Add("take back");

    /// <summary>A rig as many have one, with yesterday's backup on another disk.</summary>
    public static BackupView Rig()
    {
        // At a time of day that is the same in every picture.
        var last = DateTime.Now.Date.AddHours(-1.75).ToUniversalTime();
        BackupRow Row(string id, string name, string group, int files, double mb, int logins = 0, bool isKept = true) => new(id, name, group, true, files, (long)(mb * (1 << 20)), last, isKept, false) { Logins = logins, FilesBefore = files };
        return new BackupView
        {
            To = BackupTo.Folder, Folder = @"F:\", Pc = "RIG (Max) 7K2Q", LastGood = last, HasLooked = true, WantsClient = true, SignIn = ["Steam", "iRacing", "Discord", "VRS"],
            Rows =
            [
                Row("wesimracers", "wesimracers", "This app", 214, 3) with { More = [new("wesimracers/recordings", "Recordings of your races", "This app", false, 0, 0, null, false, false)] },
                Row("iracing", "iRacing", "Games", 7184, 16.4, isKept: false) with { More = [new("iracing/laps", "Lap files", "Games", false, 0, 0, null, false, false)] },
                Row("lmu", "Le Mans Ultimate", "Games", 781, 20.3), Row("ac-evo", "Assetto Corsa EVO", "Games", 38, 1.2) with { On = false },
                Row("simucube", "Simucube Tuner", "Wheel, pedals, shakers", 41, 0.6), Row("buttkicker", "ButtKicker HaptiConnect", "Wheel, pedals, shakers", 29, 0.1),
                Row("trading-paints", "Trading Paints", "Around the race", 1, 0.01, logins: 1) with { KeptAt = null, IsKept = false },
                Row("obs", "OBS Studio", "Sound, camera, stream", 64, 0.4, logins: 3),
            ],
        };
    }

    /// <summary>The same rig a week later, on a new PC.</summary>
    public static BackupView NewPc()
    {
        var rig = Rig();
        var note = new BackupNote();
        ReturnPlan Plan(string id, int fresh, int other, int same, int lost = 0) => new(note, BackupList.Known.Programs.First(program => program.Id == id),
            [.. Enumerable.Repeat(ReturnKind.New, fresh).Concat(Enumerable.Repeat(ReturnKind.Other, other)).Concat(Enumerable.Repeat(ReturnKind.Same, same)).Concat(Enumerable.Repeat(ReturnKind.NoPlace, lost)).Select(static kind => new ReturnFile(new BackupLine("", "", "", 0, default, ""), "", kind))]);
        IReadOnlyList<DateTime> days = [rig.LastGood!.Value, rig.LastGood!.Value.AddDays(-1), rig.LastGood!.Value.AddDays(-3)];
        return rig with
        {
            LastGood = null, Pc = "NEW (Max) 4XDA", Pcs = [new("RIG (Max) 7K2Q", rig.LastGood!.Value)], From = "RIG (Max) 7K2Q", Rows = [rig.Rows[0] with { Files = 4, KeptAt = null, IsKept = false }, rig.Rows[1] with { Files = 9, Size = 60_000, KeptAt = null, IsKept = false }],
            Back =
            [
                new("iRacing", days, days[0]) { Plan = Plan("iracing", 7175, 9, 0) }, new("Le Mans Ultimate", days, days[0]) { Plan = Plan("lmu", 0, 0, 0, 781) }, new("OBS Studio", days, days[0]) { Plan = Plan("obs", 61, 0, 3), Running = ["OBS Studio"] },
                new("Simucube Tuner", days, days[0]) { Plan = Plan("simucube", 38, 3, 0) }, new("wesimracers", days, days[0]) { Plan = Plan("wesimracers", 211, 3, 0) }, new(BackupPack.Keys, days, null) { IsLocked = true },
            ],
        };
    }
}
