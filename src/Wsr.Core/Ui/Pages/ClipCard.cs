using Wsr.Core.Clips;
using Wsr.Core.Drawing;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>The film of the last seconds: on or off, the button that saves it, and how it shall look.</summary>
internal sealed class ClipCard
{
    public const string Title = "Clip of the last seconds";
    private static readonly (int, string)[] Lengths = [(15, "15 s"), (30, "30 s"), (60, "1 min"), (120, "2 min")];
    private readonly ButtonRow _button = new(CommandKind.SaveClip);

    public void Draw(Ui ui, IAppModel app)
    {
        var (clip, desk) = (app.Settings.Clip, app.Service<IClipDesk>());
        using var card = ui.Card(Title);
        if (ui.Toggle("Film the last seconds", ref clip.On, "Something happens, you press a button, and the film of it is on your disk. No other program is needed.", also: "clip replay buffer obs game bar capture video highlight record screen")) app.Save();
        if (!clip.On) return;
        var now = desk.Now;
        if (now.Text.Length > 0) ui.Notice(now.Text, UiTheme.Warn, Shapes.Warning);
        _button.Draw(ui, app, "You save a clip with", "No button saves it yet");
        var (words, color) = now switch
        {
            { IsSaving: true } => ("Saving", UiTheme.Good), { Phase: ClipPhase.Filming } => ($"Films. A press saves the last {Words(clip.Seconds)}", UiTheme.Good), { Phase: ClipPhase.Starting } => ("Starting", UiTheme.Good),
            { Phase: ClipPhase.Stopped } => ("Does not film", UiTheme.Warn), _ => ("Begins when a game has a session", UiTheme.Text),
        };
        ui.Value("Right now", words, color);
        if (now.Last.Length > 0 && ui.RowButton("Saved last", Path.GetFileName(now.Last), "Play")) desk.Play();
        if (ui.RowButton("Your clips", desk.Folder, "Open the folder")) desk.OpenFolder();
        if (ui.RowButton("Another folder", "For the clips from now on.", "Choose a folder") && ui.Host.PickFolder("Where shall the clips go?") is { } folder)
        {
            clip.Folder = folder;
            app.Save();
        }
        DrawFilm(ui, app, clip, desk);
    }

    private static void DrawFilm(Ui ui, IAppModel app, ClipSettings clip, IClipDesk desk)
    {
        var (width, height) = desk.Size;
        var changed = ui.Segments("Length", ref clip.Seconds, Ui.OrNow(Lengths, clip.Seconds, "0 s"),
            $"The last {Words(clip.Seconds)} stay in memory, about {Mb(ClipOrder.RoomFor(clip.Seconds, ClipOrder.BitsFor(width, height, clip.PerSecond, clip.Quality)) + (long)ClipOrder.BesideTheRing)} MB in all.");
        changed |= ui.Segments("Pictures a second", ref clip.PerSecond, [(30, "30"), (60, "60")]);
        changed |= ui.Segments("Quality", ref clip.Quality, [(ClipQuality.Normal, "Normal"), (ClipQuality.High, "High")], $"One clip has about {Mb(ClipOrder.SizeOf(clip.Seconds, width, height, clip.PerSecond, clip.Quality))} MB.");
        changed |= ui.Toggle("What the PC plays", ref clip.Sound, "The game, your engineer, and whoever talks to you.");
        changed |= ui.Toggle("My microphone", ref clip.Microphone);
        changed |= ui.Toggle("After an incident too", ref clip.Incidents, "In a race a clip saves itself some seconds after your incident points went up. It shows how it came to that, and what came of it.", "accident crash contact automatic by itself");
        var screens = app.Service<IDesktop>().Screens;
        if (screens.Count > 1) changed |= ui.Choice("Screen", ref clip.Screen, [("", "The main one"), .. screens.Select(static (screen, i) => (screen.Id, $"{i + 1}: {screen.Area.Width} x {screen.Area.Height}{(screen.Primary ? ", the main one" : "")}"))]);
        changed |= DrawPart(ui, clip, desk);
        ui.Space(6);
        ui.Paragraph("Your graphics card makes the film with a part of its own, so the game loses next to nothing. It films only while a game has a session, everything on that screen, your overlays too. A clip never leaves this PC by itself.", UiTheme.Soft, ui.Small);
        ui.Space(6);
        if (changed) app.Save();
    }

    /// <summary>His words: "the racing game plays in triple monitors, if that is stream or record it is awful, so I must be able to define the area".</summary>
    private static bool DrawPart(Ui ui, ClipSettings clip, IClipDesk desk)
    {
        var ((screenWidth, screenHeight), (width, height)) = (desk.Screen, desk.Size);
        var changed = ui.Choice("Part of the screen", ref clip.Part, FilmPart.Choices,
            $"The film is {width} x {height}. Three monitors that Windows takes for one wide screen make a film that nobody can watch: the middle third is the one in front of you.");
        if (clip.Part != FilmPart.Own) return changed;
        changed |= ui.Slider("From the left", ref clip.PartX, 0, Math.Max(0, screenWidth - 64), "px");
        changed |= ui.Slider("From the top", ref clip.PartY, 0, Math.Max(0, screenHeight - 64), "px");
        changed |= ui.Slider("Width of the part", ref clip.PartWidth, 64, Math.Max(64, screenWidth), "px");
        changed |= ui.Slider("Height of the part", ref clip.PartHeight, 64, Math.Max(64, screenHeight), "px", $"Of a screen with {screenWidth} x {screenHeight}. What lies outside of it is left out.");
        return changed;
    }

    private static string Words(int seconds) => seconds switch { 60 => "minute", > 60 when seconds % 60 == 0 => $"{seconds / 60} minutes", _ => $"{seconds} seconds" };

    private static long Mb(long bytes) => (long)Math.Round(bytes / 1e6 / 5) * 5;
}
