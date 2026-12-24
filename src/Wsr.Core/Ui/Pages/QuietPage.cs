using Wsr.Core.Drawing;
using Wsr.Core.Guard;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Core.Ui.Pages;

/// <summary>What may disturb a race, what disturbed the last one, and how to stop it where it starts.</summary>
public sealed class QuietPage : Page
{
    private string _newApp = "";

    public override string Title => "Quiet";
    public override int Icon => Shapes.Shield;
    public override double RefreshEvery => 2;

    public override void Draw(Ui ui, IAppModel app)
    {
        var settings = app.Settings.Shield;
        ui.PageTitle("Quiet while racing", "Other programs stay away while the game is in front. Everything goes back to its place when you stop.");
        var changed = false;
        using (ui.Card())
        {
            changed |= ui.Toggle("Keep other programs quiet", ref settings.On);
            if (settings.On)
            {
                var screens = app.Service<IDesktop>().Screens;
                changed |= ui.Toggle("Take pop-up windows away", ref settings.CatchPopups, screens.Count > 1 ? "" : "Hides them until you stop.");
                if (settings.CatchPopups && screens.Count > 1) changed |= DrawTarget(ui, settings, screens);
                changed |= ui.Toggle("Give the keyboard back to the game", ref settings.ReturnFocus, "When another program takes it without your doing.");
                changed |= ui.Toggle("Nobody may come to the front", ref settings.BlockAll, "Not even the programs you allowed below.");
            }
        }
        DrawInterruptions(ui, app, settings, ref changed);
        DrawAllowed(ui, settings, ref changed);
        using (ui.Card("What stays as it is"))
        {
            ui.Paragraph("Questions of Windows about security, passwords and administrator rights are never suppressed. If one appears during a race, the list above says so, and what usually causes it.");
            ui.Paragraph("Windows mutes notifications by itself while a game fills the screen. The switch is called \"When playing a game\", under Notifications, Do not disturb.");
            if (ui.Button("Open notification settings")) ui.Host.OpenLink("ms-settings:notifications");
        }
        if (changed) app.Save(ui.SameStep);
    }

    /// <summary>Where caught windows go. A monitor that is not connected now counts as any other one.</summary>
    private static bool DrawTarget(Ui ui, ShieldSettings settings, IReadOnlyList<Screen> screens)
    {
        const string hide = "hide";
        List<(string, string)> places = [("", "To another monitor"), .. screens.Skip(1).Select(screen => (screen.Id, $"{Side(screen.Area, screens[0].Area)}, {screen.Area.Width} x {screen.Area.Height}")), (hide, "Hidden until you stop")];
        var target = !settings.MovePopupsToOtherMonitor ? hide : places.Exists(place => place.Item1 == settings.OtherMonitor) ? settings.OtherMonitor : "";
        if (!ui.Choice("Where they go", ref target, places)) return false;
        (settings.MovePopupsToOtherMonitor, settings.OtherMonitor) = (target != hide, target == hide ? "" : target);
        return true;
    }

    /// <summary>Where a monitor stands, seen from the one with the game.</summary>
    private static string Side(Box monitor, Box game) =>
        monitor.X >= game.Right ? "To the right one" : monitor.Right <= game.X ? "To the left one" : monitor.Y < game.Y ? "To the upper one" : "To the lower one";

    private static void DrawInterruptions(Ui ui, IAppModel app, ShieldSettings settings, ref bool changed)
    {
        using (ui.Card("What wanted to interrupt you"))
        {
            var list = app.Service<IQuietList>().Interruptions;
            if (list.Count == 0) ui.Paragraph("Nothing yet. Good.");
            for (var i = 0; i < list.Count && i < 12; i++)
            {
                var item = list[i];
                using (ui.Scope($"{item.Program}{item.Result}"))
                {
                    if (ui.Row($"{item.Program}  {(item.Times > 1 ? $"{item.Times} times" : "")}", $"{Words(item.Result)} at {item.Last:HH:mm}. {InterruptionAdvice.For(item.Program, item.Result)}", 84, out var control)
                        && item.Path.Length > 0 && ui.ButtonAt(control.Inset(0, (control.Height - ui.Px(32)) / 2), "Allow"))
                    {
                        settings.AllowedApps.Add(new AllowedApp { Name = item.Program, Process = item.Program, Path = item.Path });
                        changed = true;
                    }
                }
            }
        }
    }

    private void DrawAllowed(Ui ui, ShieldSettings settings, ref bool changed)
    {
        using (ui.Card("Always welcome", "These programs may appear and take the keyboard while you race."))
        {
            for (var i = 0; i < settings.AllowedApps.Count; i++)
            {
                var allowed = settings.AllowedApps[i];
                using (ui.Scope(i.ToString()))
                {
                    if (!ui.Row(allowed.Name.Length > 0 ? allowed.Name : allowed.Process, allowed.Path, 92, out var control) || !ui.ButtonAt(control.Inset(0, (control.Height - ui.Px(32)) / 2), "Remove")) continue;
                    settings.AllowedApps.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
            if (!ui.Button("Add a program")) return;
            _newApp = ui.Host.PickFile("Which program is always welcome?", "Programs|*.exe") ?? "";
            if (_newApp.Length == 0) return;
            var name = Path.GetFileNameWithoutExtension(_newApp);
            settings.AllowedApps.Add(new AllowedApp { Name = name, Process = name, Path = _newApp });
            changed = true;
        }
    }

    private static string Words(InterruptionResult result) => result switch
    {
        InterruptionResult.MovedAway => "Moved to another monitor",
        InterruptionResult.Hidden => "Hidden",
        InterruptionResult.FocusReturned => "Took the keyboard, given back",
        InterruptionResult.SecurityQuestion => "Asked a security question",
        _ => "Could not be moved, it runs with administrator rights",
    };
}
