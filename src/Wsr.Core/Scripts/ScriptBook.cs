using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Wsr.Core.Util;

namespace Wsr.Core.Scripts;

public enum ScriptWhen : byte
{
    ByHand,
    /// <summary>The first start of the app after the driver has signed in at Windows.</summary>
    WindowsStarts,
    GameStarts, GameEnds, OnceADay,
    /// <summary>On the first day from <see cref="ScriptEntry.Day"/> on that the driver uses this PC. When it has ended well it rests until that day comes again.</summary>
    OnceAWeek,
    /// <summary>With the press that starts his stream, before OBS: programs for the camera and the picture.</summary>
    StreamStarts,
}

/// <summary>A script of the driver, or a program that he wants to have running.</summary>
public sealed class ScriptEntry
{
    /// <summary>Never changes: a button on the wheel uses it.</summary>
    public string Id = "";
    public string Name = "";
    /// <summary>A script lies in our folder, so this is only its name. A program stays where it is, and so does a script that uses files beside it: then this is the whole way there, in the file as "{documents}/tools/fetch.ps1".</summary>
    public string File = "";
    public string Arguments = "";
    public ScriptWhen When;
    /// <summary>The day on which its week begins, for <see cref="ScriptWhen.OnceAWeek"/>.</summary>
    public DayOfWeek Day = DayOfWeek.Monday;
    /// <summary>Seconds before it starts, counted from the moment, or from the one before it in the list.</summary>
    public int Wait;
    public bool ShowsWindow;
    /// <summary>It keeps its place and its moment, and does not start: not by itself and not with a button on the wheel. Only the driver's click on the page runs it.</summary>
    public bool Paused;
    /// <summary>Minutes after which a script is stopped, 0 = never.</summary>
    public int Limit = 10;

    [JsonIgnore] public bool IsProgram => ScriptFile.KindOf(File) == ScriptKind.Program;
    /// <summary>It is not in our folder.</summary>
    [JsonIgnore] public bool StaysThere => IsProgram || File.StartsWith('{') || Path.IsPathFullyQualified(File);

    public ScriptEntry Copy() => (ScriptEntry)MemberwiseClone();
}

public enum ScriptKind : byte { None, PowerShell, Command, WindowsHost, Python, AutoHotkey, Program }

public static partial class ScriptFile
{
    public static ScriptKind KindOf(string file) => Path.GetExtension(file).ToUpperInvariant() switch
    {
        ".PS1" => ScriptKind.PowerShell,
        ".CMD" or ".BAT" => ScriptKind.Command,
        ".VBS" or ".JS" or ".WSF" => ScriptKind.WindowsHost,
        ".PY" or ".PYW" => ScriptKind.Python,
        ".AHK" => ScriptKind.AutoHotkey,
        ".EXE" or ".COM" or ".LNK" or ".URL" or ".APPREF-MS" => ScriptKind.Program,
        _ => ScriptKind.None,
    };

    /// <summary>It asks where it lies, so it probably needs what lies beside it. Taken away from there it would find nothing.</summary>
    public static bool AsksForItsFolder(string text) =>
        Array.Exists((string[])["$PSScriptRoot", "$MyInvocation", "%~dp0", "%~f0", "__file__", "sys.argv[0]", "A_ScriptDir", "A_ScriptFullPath", "WScript.ScriptFullName"], word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>It names something that lies beside it, "folders.json", or takes over another Python file from there.</summary>
    /// <param name="beside">Names of the files and folders there, without its own.</param>
    public static bool NamesOneOf(string text, IEnumerable<string> beside)
    {
        const int shortest = 4;
        var taken = Imports().Matches(text).Select(static match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        return beside.Any(name => (name.Length >= shortest && name.Contains('.') && text.Contains(name, StringComparison.OrdinalIgnoreCase)) || taken.Contains(Path.GetFileNameWithoutExtension(name)));
    }

    [GeneratedRegex(@"^\s*(?:import|from)\s+(\w+)", RegexOptions.Multiline)]
    private static partial Regex Imports();

    /// <summary>For a dialog that chooses one.</summary>
    public const string Filter = "Scripts and programs|*.ps1;*.cmd;*.bat;*.vbs;*.js;*.wsf;*.py;*.pyw;*.ahk;*.exe;*.com;*.lnk;*.url";
}

/// <summary>How it went with one of them. It stays on this PC.</summary>
public sealed class ScriptState
{
    public DateTime? Last { get; set; }
    /// <summary>0 = it says that all is well.</summary>
    public int? Code { get; set; }
    /// <summary>The last lines that it has written, or why it did not run.</summary>
    public string Said { get; set; } = "";
    /// <summary>What the driver has let in: the print of the file, or the way to the program, with its moment and the words behind it. Another one, and he is asked again.</summary>
    public string Allowed { get; set; } = "";
    /// <summary>Where it was then, as <see cref="ScriptEntry.File"/>. A list out of a changed backup can name another file under the same id.</summary>
    public string At { get; set; } = "";
    /// <summary>For one that runs once a week, days on this PC: not before this one; when it was begun the last time, and how often in that week; when that run began which has ended well the last time.</summary>
    public DateOnly From { get; set; }
    public DateOnly Tried { get; set; }
    public int Tries { get; set; }
    public DateOnly Went { get; set; }
}

/// <summary>The list, in the order in which they start. It lies beside the scripts, so it goes along in the backup.</summary>
public sealed class ScriptBook
{
    public const string Folder = "scripts";
    public List<ScriptEntry> Entries { get; set; } = [];
    public List<FolderLink> Links { get; set; } = [];
    /// <summary>The places of links that he has taken off the list, as <see cref="FolderLink.At"/>. They stand on his disk as before, and without this the next look would bring them back.</summary>
    public List<string> Unwanted { get; set; } = [];

    public static ScriptBook Load(string own)
    {
        var book = SafeFile.Read(PathIn(own), static bytes => JsonSerializer.Deserialize(bytes, ScriptJson.Default.ScriptBook)) ?? new ScriptBook();
        // What is missing in the file is null here, whatever the types say. Such a line is none.
        book.Entries = [.. (book.Entries ?? []).Where(static entry => entry is { Id: not null, Name: not null, File: not null, Arguments: not null })];
        book.Links = [.. (book.Links ?? []).Where(static link => link is { At: not null, Target: not null })];
        book.Unwanted = [.. (book.Unwanted ?? []).Where(static at => at is not null)];
        return book;
    }

    public void Save(string own) => SafeFile.Write(PathIn(own), JsonSerializer.SerializeToUtf8Bytes(this, ScriptJson.Default.ScriptBook));

    private static string PathIn(string own) => Path.Combine(own, Folder, "scripts.json");
}

/// <summary>What this PC remembers about them. Not beside the scripts: on another PC, brought back from a backup, nothing of it is true, and every script waits until the driver has looked at it once.</summary>
public sealed class ScriptMemory
{
    /// <summary>By <see cref="ScriptEntry.Id"/>.</summary>
    public Dictionary<string, ScriptState> States { get; set; } = [];
    /// <summary>When the driver has signed in at Windows, the last time that this counted as a start.</summary>
    public string SignedIn { get; set; } = "";
    public DateOnly Day { get; set; }

    public static ScriptMemory Load(string own) => SafeFile.Read(PathIn(own), static bytes => JsonSerializer.Deserialize(bytes, ScriptJson.Default.ScriptMemory)) ?? new ScriptMemory();

    public void Save(string own) => SafeFile.Write(PathIn(own), JsonSerializer.SerializeToUtf8Bytes(this, ScriptJson.Default.ScriptMemory));

    private static string PathIn(string own) => Path.Combine(own, "scripts-state.json");
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.KebabCaseLower, WriteIndented = true, IncludeFields = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(ScriptBook))]
[JsonSerializable(typeof(ScriptMemory))]
internal sealed partial class ScriptJson : JsonSerializerContext;
