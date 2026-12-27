using Wsr.Core.Scripts;

namespace Wsr.Tests;

/// <summary>His scripts in whatever state a test or a picture wants to see.</summary>
internal sealed class StandInScripts : IScriptDesk
{
    public List<ScriptRow> All { get; } = [];
    public IReadOnlyList<ScriptRow> Rows => All;
    public string Folder => "scripts";
    public List<string> Asked { get; } = [];
    public string Trouble { get; set; } = "";
    public List<LinkRow> Folders { get; } = [];
    public IReadOnlyList<LinkRow> Links => Folders;

    public string Add(string file)
    {
        Asked.Add($"add {file}");
        if (Trouble.Length == 0) All.Add(new ScriptRow(new ScriptEntry { Id = $"id{All.Count}", Name = Path.GetFileNameWithoutExtension(file), File = Path.GetFileName(file) }, new ScriptState()) { IsAllowed = true, IsThere = true });
        return Trouble;
    }

    public (int Added, string Trouble) AddFolder(string folder)
    {
        Asked.Add($"add folder {folder}");
        return Trouble.Length == 0 ? (26, "") : (0, Trouble);
    }

    public void Change(ScriptEntry entry) => Asked.Add($"change {entry.Name}, {entry.When}, {entry.Wait} s, {entry.Arguments}, {entry.ShowsWindow}, {entry.Limit} min");
    public void Arrange(IReadOnlyList<string> ids) => Asked.Add($"arrange {string.Join(' ', ids)}");
    public void Remove(string id) => Asked.Add($"remove {id}");
    public void Pause(string id, bool on)
    {
        Asked.Add($"{(on ? "pause" : "go on")} {id}");
        if (All.FirstOrDefault(row => row.Entry.Id == id) is { } row) row.Entry.Paused = on;
    }
    public void PutBack() => Asked.Add("put back");
    public void Watch()
    {
    }
    public void Allow(string id) => Asked.Add($"allow {id}");
    public void Run(string id) => Asked.Add($"run {id}");
    public void Stop(string id) => Asked.Add($"stop {id}");
    public void LookAtLinks() => Asked.Add("look at links");
    public string Make(FolderLink link)
    {
        Asked.Add($"make {link.At}");
        return Trouble;
    }
    public string AddLink(string place, string target)
    {
        Asked.Add($"link {place} to {target}");
        return Trouble;
    }
    public void Forget(FolderLink link) => Asked.Add($"forget {link.At}");
    public void PutBack(FolderLink link) => Asked.Add($"put back {link.At}");

    /// <summary>What somebody with a rig, a camera and a second disk may have there.</summary>
    public static StandInScripts Rig()
    {
        var desk = new StandInScripts();
        var today = DateTime.Now.Date.AddHours(0.2).ToUniversalTime();
        ScriptRow Row(string id, string name, string file, ScriptWhen when, int wait, int? code, string said = "") =>
            new(new ScriptEntry { Id = id, Name = name, File = file, When = when, Wait = wait }, new ScriptState { Last = code is null ? null : today, Code = code, Said = said }) { IsAllowed = true, IsThere = true, Place = Path.Combine("scripts", file) };
        desk.All.AddRange([
            Row("sound", "Voicemeeter", @"C:\Program Files (x86)\VB\Voicemeeter\voicemeeter8x64.exe", ScriptWhen.WindowsStarts, 5, 0), Row("paints", "Trading Paints", @"C:\Program Files (x86)\Trading Paints\Trading Paints.exe", ScriptWhen.WindowsStarts, 10, 0),
            Row("clean", "Old paints and replays", "clean-up.ps1", ScriptWhen.OnceADay, 0, 0, "Paints older than 30 days: 412 files, 3.1 GB\nReplays older than 30 days: 9 files, 6.4 GB\nAll of it lies in the recycle bin."),
            Row("lights", "Lights of the rig", "lights.py", ScriptWhen.GameStarts, 0, 1, "Traceback (most recent call last):\nConnectionError: no answer from 192.168.1.40"),
            Row("router", "Router first", "router.cmd", ScriptWhen.ByHand, 0, null) with { IsAllowed = false },
        ]);
        desk.Folders.AddRange([
            new(new("{documents}/iRacing/paint", "D:/iRacing/paint"), @"C:\Users\Max\Documents\iRacing\paint", @"D:\iRacing\paint", LinkHealth.Good), new(new("{documents}/iRacing/telemetry", "E:/telemetry"), @"C:\Users\Max\Documents\iRacing\telemetry", @"E:\telemetry", LinkHealth.Broken),
        ]);
        return desk;
    }
}
