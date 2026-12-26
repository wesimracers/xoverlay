namespace Wsr.Core.Backup;

public enum BackupWork : byte { Nothing, Looking, Saving, SigningIn, Fetching, BringingBack }

/// <summary>A folder on this PC that another program brings into its cloud, "Google Drive".</summary>
public sealed record CloudFolder(string Name, string Path);

/// <summary>A program in the list of what goes along.</summary>
/// <param name="Id">For <see cref="IBackupDesk.Tick"/>: "iracing", and "iracing/laps" for something large of it.</param>
/// <param name="Size">Bytes of its files now, unpacked.</param>
/// <param name="KeptAt">When its newest package was made, null = never.</param>
/// <param name="IsKept">That package holds what is there now.</param>
/// <param name="Shrunk">There is so much less than last time that the driver has to say if that is right. Until then the good one is not touched.</param>
public sealed record BackupRow(string Id, string Name, string Group, bool On, int Files, long Size, DateTime? KeptAt, bool IsKept, bool Shrunk)
{
    public IReadOnlyList<BackupRow> More { get; init; } = [];
    public bool IsOwn { get; init; }
    /// <summary>Where it lies, for a folder of his own.</summary>
    public string Place { get; init; } = "";
    /// <summary>So many of its files hold a login.</summary>
    public int Logins { get; init; }
    /// <summary>So many files and folders cannot be read here, or lie only in a cloud.</summary>
    public int Unread { get; init; }
    /// <summary>Files that were there the last time.</summary>
    public int FilesBefore { get; init; }
}

/// <summary>A program that can be brought back.</summary>
/// <param name="Versions">When its packages were made, the newest first.</param>
/// <param name="Chosen">Which of them. Null = it stays in the backup.</param>
public sealed record ReturnRow(string Name, IReadOnlyList<DateTime> Versions, DateTime? Chosen)
{
    /// <summary>As soon as it was compared with this PC. Null before.</summary>
    public ReturnPlan? Plan { get; init; }
    /// <summary>Programs that have to be closed first.</summary>
    public IReadOnlyList<string> Running { get; init; } = [];
    /// <summary>It needs the code.</summary>
    public bool IsLocked { get; init; }
    /// <summary>What has become of it. Empty = not yet.</summary>
    public string Result { get; init; } = "";
}

/// <summary>Everything the page shows, as one snapshot.</summary>
public sealed record BackupView
{
    public static readonly BackupView Empty = new();

    public BackupTo To { get; init; }
    public string Folder { get; init; } = "";
    public string Pc { get; init; } = "";
    public bool AtTheEnd { get; init; } = true;
    /// <summary>At Google.</summary>
    public bool SignedIn { get; init; }
    /// <summary>This version has no Google client of its own: his counts.</summary>
    public bool WantsClient { get; init; }
    /// <summary>The page of a sign-in that goes on.</summary>
    public string SignInLink { get; init; } = "";
    public IReadOnlyList<CloudFolder> Clouds { get; init; } = [];
    public IReadOnlyList<BackupRow> Rows { get; init; } = [];
    public bool HasLooked { get; init; }
    public DateTime? LastGood { get; init; }
    /// <summary>The last one was cut short, or has left something large for later.</summary>
    public bool IsOpen { get; init; }
    public BackupWork Work { get; init; }
    /// <summary>What it is busy with: a program.</summary>
    public string Doing { get; init; } = "";
    /// <summary>0 to 1.</summary>
    public float Share { get; init; }
    /// <summary>What went wrong last, for the driver. Empty = nothing.</summary>
    public string Trouble { get; init; } = "";
    public bool WithKeys { get; init; }
    /// <summary>The code for the keys, as it is written down. Empty = there is none.</summary>
    public string Code { get; init; } = "";
    /// <summary>Where he has to sign in himself after a crash.</summary>
    public IReadOnlyList<string> SignIn { get; init; } = [];

    /// <summary>Names of the PCs in the backup, the newest first. Null = nobody has looked yet.</summary>
    public IReadOnlyList<string>? Pcs { get; init; }
    public string From { get; init; } = "";
    /// <summary>What can be brought back from the chosen one.</summary>
    public IReadOnlyList<ReturnRow> Back { get; init; } = [];
    /// <summary>What was brought back last can be taken back.</summary>
    public bool CanUndo { get; init; }
    /// <summary>What he has to look at now.</summary>
    public IReadOnlyList<string> After { get; init; } = [];
    /// <summary>Files of this app lie ready, and come with its next start.</summary>
    public bool WantsStart { get; init; }
}

/// <summary>The backup, for its page. Every call returns at once; what it leads to stands in the next <see cref="View"/>.</summary>
public interface IBackupDesk
{
    BackupView View { get; }

    /// <summary>Looks again what is on this PC.</summary>
    void Look();
    void Choose(BackupTo to, string folder = "");
    void AtTheEnd(bool on);
    void Tick(string id, bool on);
    void Add(string folder);
    void Remove(string id);
    /// <summary>That there is so much less of it now is right.</summary>
    void Agree(string id);
    /// <summary>Keys and logins go along, locked. The first time a code is made.</summary>
    void WithKeys(bool on);
    /// <summary>Writes the page that he needs when this PC is gone, see <see cref="BackupSheet"/>.</summary>
    /// <returns>Why it did not work, for the driver. Empty = it is there.</returns>
    string SaveSheet(string folder);

    /// <summary>Opens the sign-in at Google in the browser.</summary>
    /// <param name="clientFile">The file of his Google client, or his <see cref="BackupSheet"/>. Empty = the one of last time, or the one of this version.</param>
    void SignIn(string clientFile = "");
    void SignOut();

    void BackUp();
    /// <summary>What it does now.</summary>
    void Stop();

    /// <summary>Looks what lies there.</summary>
    void FindBackups();
    void From(string pc);
    /// <param name="made">Null = leave it where it is.</param>
    void Pick(string name, DateTime? made);
    /// <summary>With the code that he has written down.</summary>
    void Open(string code);
    /// <summary>Fetches what is chosen and compares it with this PC. Nothing changes yet.</summary>
    void Compare();
    void BringBack();
    void TakeBack();
}
