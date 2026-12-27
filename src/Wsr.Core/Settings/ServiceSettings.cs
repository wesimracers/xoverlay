namespace Wsr.Core.Settings;

/// <summary>
/// Keeps other programs quiet while a game is in front: ordinary windows and the keyboard, nothing else. Questions of
/// Windows about security and administrator rights are never suppressed, see <see cref="Guard.QuietRules"/>.
/// </summary>
public sealed class ShieldSettings
{
    public bool On = true;
    /// <summary>Hide windows that pop up over the game, or move them to another monitor when there is one.</summary>
    public bool CatchPopups = true;
    /// <summary>What opens by itself is hidden on every monitor, and notifications of Windows too. Off = only what lies over the game.</summary>
    public bool EveryMonitor = true;
    /// <summary>Windows' own "Do not disturb" is on while a game runs, and stands as before afterwards.</summary>
    public bool DoNotDisturb = true;
    /// <summary>Only without <see cref="EveryMonitor"/>: somewhere it has to go.</summary>
    public bool MovePopupsToOtherMonitor = true;
    /// <summary>Id of the monitor for caught windows, see <see cref="Overlays.Screen"/>. Empty = automatic.</summary>
    public string OtherMonitor = "";
    /// <summary>Give the keyboard back to the game when another program takes it.</summary>
    public bool ReturnFocus = true;
    /// <summary>Windows setting that stops programs from taking the foreground.</summary>
    public bool LockFocus = true;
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
}

/// <summary>The chat is on when at least one platform is on.</summary>
public sealed class ChatSettings
{
    public bool Twitch, YouTube, Discord;
    public string TwitchChannel = "";
    public string YouTubeChannel = "";
    /// <summary>Channel ids. Empty = every channel the bot can read.</summary>
    public List<string> DiscordChannels = [];
    /// <summary>The id of an app that the driver has registered there himself. It is public, and counts only while this version has none of its own, see <see cref="Chat.ClientIds"/>.</summary>
    public string TwitchClient = "";
    /// <summary>The settings of Overlay Manager have been searched for the widget with his pulse. The widget itself is a secret and never stands here.</summary>
    public bool OldWidgetSeen;
    /// <summary>Answer from the app. Off = it only reads, and asks Twitch only for the right to read.</summary>
    public bool Replies = true;
    /// <summary>The mark button also sets a marker in the Twitch recording. Needs a right of its own.</summary>
    public bool TwitchMarks;
    /// <summary>Words to hide besides the built-in insults. A star at the end stands for any ending.</summary>
    public List<string> HiddenWords = [];
    public bool ReadAloud;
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
    /// <summary>His own overlays on the screen are left out of every recording, stream and screenshot: viewers get those of <see cref="Page"/>.</summary>
    public bool OnlyMine;
    /// <summary>The pit wall: overlays on a phone or tablet in the same network, with a secret code. It can only look, never send commands. As it is the driver's own screen, it takes his <see cref="AppSettings.Look"/>.</summary>
    public OutputSettings Phone = new() { Overlays = { ["standings"] = new() { On = true }, ["fuel"] = new() { On = true }, ["strategy"] = new() { On = true } } };
    /// <summary>A page for an old phone on the door: "Racing, free at about 21:48". No names, no race data.</summary>
    public bool Door;
    public int Port = 8765;
    /// <summary>Fuel, stops and strategy reach viewers only after they are done.</summary>
    public bool HideStrategy = true;
    public string ObsAddress = "";
    /// <summary>For the press that starts the stream. Empty = where its installer says.</summary>
    public string ObsPath = "";
    /// <summary>Name of the profile of OBS with which it goes live. Empty = found by itself, see <see cref="Chat.ObsSetup.For"/>.</summary>
    public string ObsProfile = "";
    /// <summary>Seconds between his programs for camera and picture and OBS.</summary>
    public int ObsWait = 5;
    /// <summary>Which part of the game viewers get, see <see cref="FilmPart"/>. The app cuts the source in OBS to it when the stream starts.</summary>
    public string Part = "";
    /// <summary>His own part in dots of that source, from its upper left corner.</summary>
    public int PartX, PartY, PartWidth = 1920, PartHeight = 1080;

    /// <summary>The one rule for everything that goes to OBS.</summary>
    public bool MayBeSeen(Overlays.Audience audience) => audience == Overlays.Audience.Everybody || (audience == Overlays.Audience.NotRivals && !HideStrategy);
}

public enum ClipQuality : byte { Normal, High }

/// <summary>The film of the last seconds, see <see cref="Clips.ClipRing"/>.</summary>
public sealed class ClipSettings
{
    /// <summary>Record while a game has a session. The graphics card does the work, and only the last seconds are kept, in memory.</summary>
    public bool On;
    public int Seconds = 30;
    /// <summary>Pictures.</summary>
    public int PerSecond = 30;
    public ClipQuality Quality;
    /// <summary>What the PC plays.</summary>
    public bool Sound = true;
    public bool Microphone;
    /// <summary>In a race a clip saves itself after every incident of his, see <see cref="Clips.IncidentWatch"/>.</summary>
    public bool Incidents;
    /// <summary>See <see cref="Overlays.Screen.Id"/>. Empty = the main one.</summary>
    public string Screen = "";
    /// <summary>Which part of that screen: all of it (empty), <see cref="FilmPart.Middle"/> or <see cref="FilmPart.Own"/>.</summary>
    public string Part = "";
    /// <summary>His own part in dots of the screen, from its upper left corner.</summary>
    public int PartX, PartY, PartWidth = 1920, PartHeight = 1080;
    /// <summary>Empty = "wesimracers" in his folder for videos.</summary>
    public string Folder = "";

    /// <summary>The part that is filmed of a screen of this size.</summary>
    public Clips.ClipArea AreaOn(int width, int height) => FilmPart.Of(Part, PartX, PartY, PartWidth, PartHeight, width, height);
}

/// <summary>Which part of a screen goes into a film or a stream. Three monitors side by side make a picture that nobody can watch.</summary>
public static class FilmPart
{
    public const string Whole = "", Middle = "middle", Own = "own";
    public static readonly (string, string)[] Choices = [(Whole, "All of it"), (Middle, "The middle third"), (Own, "A part of my own")];

    public static Clips.ClipArea Of(string part, int x, int y, int wide, int high, int width, int height) => part switch
    {
        Middle => Clips.ClipArea.MiddleThird(width, height),
        Own => new Clips.ClipArea(x, y, wide, high).On(width, height),
        _ => default,
    };
}

public sealed class RecordingSettings
{
    /// <summary>Keep the race data so that the review, the engineer and learning can use it. Off = no recording, no entry in the list of races, nothing learned; only what the driver marks or records by hand.</summary>
    public bool On = true;
    public int MaxTotalMb = 2000;
    /// <summary>Learn from the telemetry files that the games have written before this app came. Null = he has not been asked. Needs <see cref="On"/>.</summary>
    public bool? OldTelemetry;
    /// <summary>Marks in the replay buffer of OBS when something happens.</summary>
    public bool MarkObsReplay;
}
