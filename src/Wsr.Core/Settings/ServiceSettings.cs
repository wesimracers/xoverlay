namespace Wsr.Core.Settings;

/// <summary>Protection against anything that could interrupt a race. Works only while a game runs.</summary>
public sealed class ShieldSettings
{
    public bool On = true;
    /// <summary>Hide windows that pop up over the game, or move them to another monitor when there is one.</summary>
    public bool CatchPopups = true;
    public bool MovePopupsToOtherMonitor = true;
    /// <summary>Id of the monitor for caught windows, see <see cref="Overlays.Screen"/>. Empty = automatic.</summary>
    public string OtherMonitor = "";
    /// <summary>Give the keyboard back to the game when another program takes it.</summary>
    public bool ReturnFocus = true;
    /// <summary>Windows setting that stops programs from taking the foreground.</summary>
    public bool LockFocus = true;
    public bool MuteNotifications = true;
    public bool BlockFirewallPrompts = true;
    /// <summary>No administrator questions while racing. Some programs cannot start during that time.</summary>
    public bool BlockAdminPrompts = true;
    /// <summary>Nobody may come to the front: the list below is kept but ignored.</summary>
    public bool BlockAll;
    /// <summary>Programs that may come to the front.</summary>
    public List<AllowedApp> AllowedApps = [];
    /// <summary>Game programs without ".exe" that switch the protection on, also games without overlays.</summary>
    public List<string> Games = ["iRacingSim64DX11", "Le Mans Ultimate", "rFactor2", "acs", "acs_x86", "AssettoCorsaEVO"];
    /// <summary>Seconds after the user's own click or key during which new windows are welcome.</summary>
    public float OwnActionGrace = 2.5f;
}

/// <summary>The full path decides when there is one, else the program name without ".exe".</summary>
public sealed class AllowedApp
{
    public string Name = "";
    public string Process = "";
    public string Path = "";
    /// <summary>For apps from the Microsoft Store.</summary>
    public string StoreId = "";
}

/// <summary>The chat is on when at least one platform is on.</summary>
public sealed class ChatSettings
{
    public bool Twitch, YouTube, Discord;
    public string TwitchChannel = "";
    public string YouTubeChannel = "";
    /// <summary>Channel ids. Empty = every channel the bot can read.</summary>
    public List<string> DiscordChannels = [];
    public bool ReadAloud;
    /// <summary>Let the AI suggest or shorten replies. Sends chat text to the AI service.</summary>
    public bool AiHelp;
}

public sealed class StreamSettings
{
    /// <summary>Hides the game from viewers while a setup could be seen. With this, <see cref="Page"/> and <see cref="Phone"/> all off there is no web server at all.</summary>
    public bool GarageCover;
    /// <summary>Empty = no text.</summary>
    public string GarageText = "IN THE GARAGE";
    public string GarageColor = "#0E1116";
    public string GarageTextColor = "#F2F4F7";
    /// <summary>What viewers see in OBS. They want names; the driver knows his rivals by number.</summary>
    public OutputSettings Page = new() { Overlays = { ["standings"] = new() { On = true, Columns = [new() { Id = "name" }] }, ["relative"] = new() { On = true, Columns = [new() { Id = "name" }] } } };
    /// <summary>The pit wall: overlays on a phone or tablet in the same network, with a secret code. It can only look, never send commands. As it is the driver's own screen, it takes his <see cref="AppSettings.Look"/>.</summary>
    public OutputSettings Phone = new() { Overlays = { ["standings"] = new() { On = true }, ["fuel"] = new() { On = true }, ["strategy"] = new() { On = true } } };
    public int Port = 8765;
    /// <summary>Fuel, stops and strategy reach viewers only after they are done.</summary>
    public bool HideStrategy = true;
    public string ObsAddress = "";

    /// <summary>The one rule for everything that goes to OBS.</summary>
    public bool MayBeSeen(Overlays.Audience audience) => audience == Overlays.Audience.Everybody || (audience == Overlays.Audience.NotRivals && !HideStrategy);
}

public sealed class RecordingSettings
{
    /// <summary>Keep the race data so that the review, the engineer and learning can use it.</summary>
    public bool On = true;
    public int MaxTotalMb = 2000;
    /// <summary>Marks in the replay buffer of OBS when something happens.</summary>
    public bool MarkObsReplay;
}
