using System.Text.Json;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

public enum BackupTo : byte { Nowhere, Folder, GoogleDrive }

/// <summary>A folder that the driver has added himself.</summary>
public sealed record OwnBackupFolder(string Name, string Path);

/// <summary>The newest package of a program that is safe.</summary>
/// <param name="Print">See <see cref="BackupFound.Print"/>. Empty when something in it could not be read: then the next one is made anyway.</param>
/// <param name="Bytes">Of its files, before they were packed.</param>
public sealed record KeptPack(string Print, DateTime Made, int Files, long Bytes, long Packed);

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
    /// <summary>What this PC is called there, by the place. Packages with this name are ours.</summary>
    public Dictionary<string, string> Names { get; set; } = [];
    /// <summary>When the PC shuts down. Off = when the app starts.</summary>
    public bool AtTheEnd { get; set; } = true;
    /// <summary>Ids of programs that stay here.</summary>
    public List<string> Without { get; set; } = [];
    /// <summary>What large thing goes along: "iracing/laps".</summary>
    public List<string> Also { get; set; } = [];
    public List<OwnBackupFolder> Own { get; set; } = [];
    /// <summary>Keys and files with logins go along, locked.</summary>
    public bool WithKeys { get; set; }
    /// <summary>By the name of the program.</summary>
    public Dictionary<string, KeptPack> Kept { get; set; } = [];
    /// <summary>By the name of the program: the print of a state that is much smaller than the one before, and that the driver has called right.</summary>
    public Dictionary<string, string> Agreed { get; set; } = [];
    /// <summary>When the last one came to its end.</summary>
    public DateTime? LastGood { get; set; }
    public DateTime? LastTry { get; set; }
    /// <summary>The last one was cut short, or has left something large for a calmer moment.</summary>
    public bool IsOpen { get; set; }

    public static BackupBook Load(string own) => SafeFile.Read(Path.Combine(own, FileName), static bytes => JsonSerializer.Deserialize(bytes, BackupJson.Default.BackupBook)) ?? new BackupBook();

    public void Save(string own) => SafeFile.Write(Path.Combine(own, FileName), JsonSerializer.SerializeToUtf8Bytes(this, BackupJson.Default.BackupBook));
}
