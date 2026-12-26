namespace Wsr.Core.Backup;

public enum BackupWork : byte { Nothing, Looking, Saving, SigningIn, Fetching, BringingBack, Deleting }

/// <summary>A folder on this PC that another program brings into its cloud, "Google Drive".</summary>
public sealed record CloudFolder(string Name, string Path)
{
    public const string Google = "Google Drive";
}

/// <summary>A program that the driver has taken off the list.</summary>
public sealed record ProgramOff(string Id, string Name);

/// <summary>A PC that has a backup there, and when its newest package was made.</summary>
public sealed record BackupPc(string Name, DateTime Newest);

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
    /// <summary>So many links to other folders are not followed.</summary>
    public int Links { get; init; }
    /// <summary>So many files are more than one program can have here.</summary>
    public int TooMany { get; init; }
    /// <summary>So many files are missing in the newest package: another program had them open.</summary>
    public int Missed { get; init; }
    /// <summary>When the last one was made that has all of them. Null = there is none.</summary>
    public DateTime? WholeAt { get; init; }
    public bool IsHuge { get; init; }
    /// <summary>Files that were there the last time, and how many of them held a login.</summary>
    public int FilesBefore { get; init; }
    public int LoginsBefore { get; init; }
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
    /// <summary>The one that was brought back last.</summary>
    public DateTime? Done { get; init; }
    /// <summary>A folder that he had added himself: it goes where he says, and the backup does not decide that.</summary>
    public bool IsOwn { get; init; }
    /// <summary>Where it was. Empty until it was compared.</summary>
    public string Was { get; init; } = "";
    /// <summary>The same as it stands in the backup.</summary>
    public string At { get; init; } = "";
    /// <summary>He can have it there again.</summary>
    public bool CanGoBack { get; init; }
    /// <summary>Where he wants it. Empty = he has not said yet.</summary>
    public string Place { get; init; } = "";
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
    public IReadOnlyList<ProgramOff> Off { get; init; } = [];
    /// <summary>Names of programs that were left out the last time, because there is so much less of them. They wait for his word.</summary>
    public IReadOnlyList<string> Asks { get; init; } = [];
    /// <summary>So many files with logins were open in other programs, and are not in the locked package yet.</summary>
    public int KeysMissed { get; init; }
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
    /// <summary>He has it somewhere else than on this PC.</summary>
    public bool KeepsCode { get; init; }
    /// <summary>Something lies there that only the code opens.</summary>
    public bool HasLocked { get; init; }
    /// <summary>Where he has to sign in himself after a crash.</summary>
    public IReadOnlyList<string> SignIn { get; init; } = [];

    /// <summary>The PCs in the backup, the newest first. Null = nobody has looked yet.</summary>
    public IReadOnlyList<BackupPc>? Pcs { get; init; }
    public string From { get; init; } = "";
    /// <summary>What can be brought back from the chosen one.</summary>
    public IReadOnlyList<ReturnRow> Back { get; init; } = [];
    /// <summary>What was brought back last, and can be taken back.</summary>
    public BroughtBack? Brought { get; init; }
    /// <summary>What he has to look at now.</summary>
    public IReadOnlyList<string> After { get; init; } = [];
    /// <summary>His own two files came from another PC, and its code opens the keys. In this folder.</summary>
    public string AsksCodeFor { get; init; } = "";
    /// <summary>He has put a credentials.json of another PC there himself, and it waits for its code.</summary>
    public bool KeysWait { get; init; }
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
    /// <summary>A folder of his own, or a single file.</summary>
    void Add(string path, bool isFile = false);
    /// <summary>It does not go along any more, and is not in the list.</summary>
    /// <param name="withBackups">What is kept of it goes too.</param>
    void TakeOff(string id, bool withBackups);
    /// <summary>One that he has taken off the list.</summary>
    void PutBack(string id);
    /// <summary>That there is so much less of it now is right.</summary>
    void Agree(string id);
    /// <summary>Keys and logins go along, locked, unless he says no. The first time a code is made.</summary>
    void WithKeys(bool on);
    /// <summary>He has written the code down.</summary>
    void KeepsCode();
    /// <summary>Writes the page that he needs when this PC is gone, see <see cref="BackupSheet"/>.</summary>
    /// <returns>Why it did not work, for the driver. Empty = it is there.</returns>
    string SaveSheet(string folder);

    /// <summary>The folder in which the two files lie.</summary>
    string Home { get; }
    /// <summary>settings.json and credentials.json into a folder of their own there, for whoever wants no Google and no list.</summary>
    /// <returns>That folder, or why it did not work, for the driver.</returns>
    (string Folder, string Trouble) SaveTwo(string folder);
    /// <summary>The two files out of that folder: they take their places with the next start, and can be taken back.</summary>
    /// <param name="code">Of the PC they come from. Empty = it is asked for when it is needed.</param>
    /// <param name="withKeys">False = only the settings.</param>
    void BringTwo(string folder, string code = "", bool withKeys = true);
    /// <summary>The code for a credentials.json that he has put there himself. Empty = he does not want it.</summary>
    /// <returns>False when it does not fit.</returns>
    bool EnterCode(string code);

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
    /// <summary>Where a folder of his own shall go on this PC.</summary>
    void Put(string name, string folder);
    /// <summary>With the code that he has written down.</summary>
    void Open(string code);
    /// <summary>Fetches what is chosen and compares it with this PC. Nothing changes yet.</summary>
    void Compare();
    void BringBack();
    void TakeBack();
}
