namespace Wsr.Core.Settings;

/// <summary>Protection against anything that could interrupt a race. Works only while a game runs.</summary>
public sealed class ShieldSettings
{
    public bool On = true;
    /// <summary>Hide windows that pop up over the game, or move them to another monitor when there is one.</summary>
    public bool CatchPopups = true;
    public bool MovePopupsToOtherMonitor = true;
    /// <summary>Device name of the monitor for caught windows, empty = automatic.</summary>
    public string OtherMonitor = "";
    /// <summary>Give the keyboard back to the game when another program takes it.</summary>
    public bool ReturnFocus = true;
    /// <summary>Windows setting that stops programs from taking the foreground.</summary>
    public bool LockFocus = true;
    public bool MuteNotifications = true;
    public bool BlockFirewallPrompts = true;
    /// <summary>No administrator questions while racing. Some programs cannot start during that time.</summary>
    public bool BlockAdminPrompts = true;
    /// <summary>Programs that may come to the front, by file name.</summary>
    public List<string> AllowedApps = [];
    /// <summary>Seconds after the user's own click or key during which new windows are welcome.</summary>
    public float OwnActionGrace = 2.5f;
}

public sealed class ChatSettings
{
    public bool On;
    public bool Twitch, YouTube, Discord;
    public string TwitchChannel = "";
    public string YouTubeChannel = "";
    public List<string> DiscordChannels = [];
    public bool ReadAloud;
    public string RecordHotkey = "Ctrl+Alt+F9";
    public string ReadHotkey = "Ctrl+Alt+F10";
    public string SendHotkey = "Ctrl+Alt+F11";
    /// <summary>Let the AI suggest or shorten replies. Sends chat text to the AI service.</summary>
    public bool AiHelp;
}

public sealed class StreamSettings
{
    /// <summary>Small web server on this PC for OBS and for phones. Off = no server at all.</summary>
    public bool GarageCover;
    public bool StreamPage;
    /// <summary>Overlays on a phone or tablet in the same network, with a secret code.</summary>
    public bool PitWall;
    public int Port = 8765;
    /// <summary>Overlays shown on the stream page and on phones, by id.</summary>
    public List<string> StreamOverlays = ["standings", "relative"];
    public List<string> PhoneOverlays = ["standings", "fuel", "strategy"];
    /// <summary>Fuel, stops and strategy reach viewers only after they are done.</summary>
    public bool HideStrategy = true;
    public string ObsAddress = "";
    /// <summary>Pulsoid heart rate.</summary>
    public bool HeartRate;
}

public sealed class RecordingSettings
{
    /// <summary>Keep the race data so that the review, the engineer and learning can use it.</summary>
    public bool On = true;
    public int MaxTotalMb = 2000;
    /// <summary>Marks in the replay buffer of OBS when something happens.</summary>
    public bool MarkObsReplay;
}
