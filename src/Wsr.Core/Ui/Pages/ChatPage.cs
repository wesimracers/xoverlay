using Wsr.Core.Chat;
using Wsr.Core.Drawing;

namespace Wsr.Core.Ui.Pages;

/// <summary>What the chat page needs from the chat. Recording, sending, reading and silence go through the same commands as the buttons on the wheel.</summary>
public interface IChatDesk
{
    /// <summary>The state of everything, replaced as a whole.</summary>
    ChatView View { get; }

    /// <summary>Who gets the next answer. Null = the desk chooses again by itself.</summary>
    void Address(ChatTarget? target);

    void Write(string draft);

    /// <summary>Opens the sign-in in the browser.</summary>
    /// <param name="clientFile">YouTube: the file from the user's Google project, empty = the one of last time.</param>
    void SignIn(ChatPlatform platform, string clientFile = "");

    void StopSignIn();

    /// <summary>Stores a key, a token or a password under its name; empty = forget it.</summary>
    void Keep(string secret, string value);

    void TestObs();
}

/// <summary>A sign-in that is going on, or why the last one failed.</summary>
/// <param name="Link">Empty until the service has answered.</param>
/// <param name="Code">To compare with the browser; empty when the service shows none.</param>
public sealed record SignInStep(ChatPlatform Platform, string Link, string Code, string Trouble = "");

/// <summary>Everything the chat page shows.</summary>
public sealed record ChatView
{
    public static readonly ChatView Empty = new();

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<ChatMessage> Messages { get; init; } = [];
    /// <summary>Whole rooms one can write to.</summary>
    public IReadOnlyList<ChatTarget> Everyone { get; init; } = [];
    public ChatTarget? Target { get; init; }
    public string Draft { get; init; } = "";
    public int LongestDraft { get; init; } = 500;
    /// <summary>What happened to the last answer, or why something does not work.</summary>
    public string Note { get; init; } = "";
    public bool Recording { get; init; }
    public bool Reading { get; init; }
    public bool Silent { get; init; }
    public bool CanRecord { get; init; }
    public bool CanRead { get; init; }
    public IReadOnlyDictionary<ChatPlatform, PartStatus> Services { get; init; } = new Dictionary<ChatPlatform, PartStatus>();
    public SignInStep? SignIn { get; init; }
    /// <summary>Names of the secrets that are stored.</summary>
    public IReadOnlySet<string> Kept { get; init; } = new HashSet<string>();
    public IReadOnlyList<ChatRoom> DiscordRooms { get; init; } = [];
    public string DiscordInvitation { get; init; } = "";
    /// <summary>The login lacks a right that something switched on needs.</summary>
    public bool TwitchNeedsMore { get; init; }
    public bool TwitchClosed { get; init; }
    public bool PulsoidClosed { get; init; }
    public int YouTubeUsed { get; init; }
    public string Obs { get; init; } = "";
}
