using System.Text.Json;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

public enum BackupTo : byte { Nowhere, Folder, GoogleDrive }

/// <summary>A folder that the driver has added himself, or a single file.</summary>
/// <param name="IsForScripts">It came by itself: a script of his needs what lies beside it.</param>
/// <param name="IsWeighed">Somebody has looked how large it is. One that came by itself and is huge stays here then, until he switches it on, and nobody decides that a second time.</param>
public sealed record OwnBackupFolder(string Name, string Path, bool IsFile = false, bool IsForScripts = false, bool IsWeighed = false);

/// <summary>The newest package of a program that is safe.</summary>
/// <param name="Print">See <see cref="BackupFound.Print"/>. Empty when something in it could not be read: then the next one is made anyway.</param>
/// <param name="Files">Without the journals of databases, like <paramref name="Bytes"/>.</param>
/// <param name="Bytes">Of its files, before they were packed.</param>
/// <param name="Missed">So many files are not in it, because another program did not let go of them.</param>
/// <param name="Whole">When the newest one was made in which all files are. It stays until there is another one, however old it gets.</param>
public sealed record KeptPack(string Print, DateTime Made, int Files, long Bytes, long Packed, int Missed = 0, DateTime? Whole = null);

/// <summary>What the locked package holds of one program.</summary>
/// <param name="Files">So many with a login.</param>
/// <param name="Made">When the last package was made that has all of them.</param>
public sealed record KeptLogins(int Files, DateTime Made);

/// <summary>
/// What the driver has chosen for his backups, and what was kept last. In the own folder of this Windows user, not in the settings: two who share their settings have different folders, and nobody wants his choice
/// of yesterday back with a step back in the settings. It does not go along itself: on another PC all of it would be wrong.
/// </summary>
public sealed class BackupBook
{
    public const string FileName = "backup.json";

    public BackupTo To { get; set; }
    public string Folder { get; set; } = "";
    /// <summary>When he has chosen that.</summary>
    public DateTime Chosen { get; set; }
    /// <summary>What this PC is called at every place: its name in Windows and four letters that no other one has. When Windows is new, or its folder has not arrived from the cloud yet, two PCs with one name must not write into one folder: the first days of the new one would push out the last good ones of the old one.</summary>
    public string Name { get; set; } = "";
    /// <summary>When the PC shuts down. Off = when the app starts.</summary>
    public bool AtTheEnd { get; set; } = true;
    /// <summary>Ids of programs that stay here.</summary>
    public List<string> Without { get; set; } = [];
    /// <summary>Ids of programs that he does not want to see in the list.</summary>
    public List<string> Off { get; set; } = [];
    /// <summary>Names of programs whose packages he wants to have deleted. Each stands here until that is done.</summary>
    public List<string> Drop { get; set; } = [];
    /// <summary>Programs that are on the list again, and whose packages have to come out of the quarantine.</summary>
    public List<string> Out { get; set; } = [];
    /// <summary>What large thing goes along: "iracing/laps".</summary>
    public List<string> Also { get; set; } = [];
    public List<OwnBackupFolder> Own { get; set; } = [];
    /// <summary>What his own folders and files are called in the backup, and where they lie. Also of those that he has taken off the list: their packages are still there, and another folder with the same name must not mix with them.</summary>
    public Dictionary<string, string> Names { get; set; } = [];
    /// <summary>Folders and files that came by themselves for his scripts, and that he does not want.</summary>
    public List<string> NotAgain { get; set; } = [];
    /// <summary>He does not want keys and files with logins to go along. They do otherwise, locked: whoever has a backup expects that everything is in it.</summary>
    public bool WithoutKeys { get; set; }
    /// <summary>He has the code for them somewhere else than on this PC. As long as he has not, they are worth nothing when it is gone.</summary>
    public bool KeepsCode { get; set; }
    /// <summary>By the name of the program.</summary>
    public Dictionary<string, KeptPack> Kept { get; set; } = [];
    /// <summary>By the name of the program too: the logins of all of them share one package. For each program the last one stays that has all of its logins, whatever becomes of the program.</summary>
    public Dictionary<string, KeptLogins> Locked { get; set; } = [];
    /// <summary>Names of programs that were left out the last time, because there is so much less of them than before. They wait for his word.</summary>
    public List<string> Asks { get; set; } = [];
    /// <summary>When the last one came to its end.</summary>
    public DateTime? LastGood { get; set; }
    public DateTime? LastTry { get; set; }
    /// <summary>The last one was cut short, or has left something large for a calmer moment.</summary>
    public bool IsOpen { get; set; }

    public static BackupBook Load(string own) => SafeFile.Read(Path.Combine(own, FileName), static bytes => JsonSerializer.Deserialize(bytes, BackupJson.Default.BackupBook)) ?? new BackupBook();

    public void Save(string own) => SafeFile.Write(Path.Combine(own, FileName), JsonSerializer.SerializeToUtf8Bytes(this, BackupJson.Default.BackupBook));
}
