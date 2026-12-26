using Wsr.Core.Drawing;
using Wsr.Core.Guard;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Core.Ui.Pages;

/// <summary>What may disturb a race, what disturbed the last one, and how to stop it where it starts.</summary>
public sealed class QuietPage : Page
{
    /// <summary>These are always there, so nobody has to see them in the list.</summary>
    private static readonly string[] Ours = ["iRacingSim64DX11", "Le Mans Ultimate", "rFactor2"];

    public override string Title => "Quiet";
    public override int Icon => Shapes.Shield;
    public override double RefreshEvery => 2;
    // public override IReadOnlyList<(string What, string Words)> Topics => [("Quiet while racing", "protection focus steal do not disturb notification popup")];  // 261226-174142 CLA
    public override IReadOnlyList<(string What, string Words)> Topics => [("Quiet while racing", "protection focus steal do not disturb notification popup dialog toast bell")];  // 261226-174142 CLA

    public override void Draw(Ui ui, IAppModel app)
    {
        var settings = app.Settings.Shield;
        const string help = "Other programs stay away while the game is in front. Everything goes back to its place when you stop.";
        var changed = ui.PageSwitch("Quiet while racing", "Keep other programs quiet", ref settings.On, help);
        ui.Paragraph(help, UiTheme.Soft);
        ui.Space();
        if (settings.On)
        {
            using (ui.Card())
            {
                var screens = app.Service<IDesktop>().Screens;
                // changed |= ui.Toggle("Take pop-up windows away", ref settings.CatchPopups, screens.Count > 1 ? "" : "Hides them until you stop.");  // 261226-174142 CLA
                changed |= ui.Toggle("Take pop-up windows away", ref settings.CatchPopups, screens.Count > 1 && !settings.EveryMonitor ? "" : "Windows, dialogs and notifications that come by themselves are hidden until you stop.");  // 261226-174142 CLA
                if (settings.CatchPopups && (screens.Count > 1 || ui.Filter.Length > 0)) changed |= ui.Toggle("On every monitor", ref settings.EveryMonitor, "Off = only what lies over the game. What stood on another monitor before stays there.");
                // if (settings.CatchPopups && screens.Count > 1) changed |= DrawTarget(ui, settings, screens);  // 261226-174142 CLA
                if (settings is { CatchPopups: true, EveryMonitor: false } && screens.Count > 1) changed |= DrawTarget(ui, settings, screens);  // 261226-174142 CLA
                changed |= ui.Toggle("Windows' own \"Do not disturb\"", ref settings.DoNotDisturb, app.Service<IQuietList>().WindowsRefuses ? "This version of Windows does not let a program switch it. Notifications are taken away all the same."
                    : "Switched on when a game starts. Afterwards it stands as you had it.");
                changed |= ui.Toggle("Give the keyboard back to the game", ref settings.ReturnFocus, "When another program takes it without your doing.");
                changed |= ui.Toggle("Nobody may come to the front", ref settings.BlockAll, "Not even the programs you allowed below.");
                changed |= DrawGames(ui, settings);
                changed |= DrawMore(ui, settings);
            }
            DrawInterruptions(ui, app, settings, ref changed);
            DrawAllowed(ui, settings, ref changed);
        }
        using (ui.Card("What stays as it is"))
        {
            ui.Paragraph("Questions of Windows about security, passwords and administrator rights are never suppressed. When one about administrator rights has come during a race, the list above says so, and what usually causes it.");
            // ui.Paragraph("Windows mutes notifications by itself while a game fills the screen. The switch is called \"When playing a game\", under Notifications, Do not disturb.");  // 261226-174142 CLA
            // removed  261226-174142 CLA
            ui.Paragraph("Programs that run with administrator rights cannot be hidden either: Windows does not let an ordinary program do that.");
            if (ui.Button("Open notification settings")) ui.Host.OpenLink("ms-settings:notifications");
        }
        if (changed) app.Save(ui.SameStep);
    }

    /// <summary>Quiet works for games too that this app has no overlays for.</summary>
    private static bool DrawGames(Ui ui, ShieldSettings settings)
    {
        if (!ui.More("Other games")) return false;
        var changed = false;
        foreach (var game in settings.Games.Where(game => !Ours.Contains(game, StringComparer.OrdinalIgnoreCase)).ToArray())
            if (ui.RowRemove(game switch { "acs" => "Assetto Corsa", "acs_x86" => "Assetto Corsa, 32 bit", "AssettoCorsaEVO" => "Assetto Corsa EVO", _ => game }, $"{game}.exe")) changed |= settings.Games.Remove(game);
        if (!ui.Button("Add a game") || Path.GetFileNameWithoutExtension(ui.Host.PickFile("Which game needs quiet too?", "Programs|*.exe")) is not { Length: > 0 } added) return changed;
        if (settings.Games.Contains(added, StringComparer.OrdinalIgnoreCase)) return changed;
        settings.Games.Add(added);
        return true;
    }

    private static bool DrawMore(Ui ui, ShieldSettings settings)
    {
        if (!ui.More()) return false;
        var changed = ui.Toggle("Lock the front with Windows' own rule", ref settings.LockFocus, "Then most programs cannot even try. It counts from the next start of a game, and Windows gets its own value back when the game closes.");
        return changed | ui.Slider("Welcome after your own click", ref settings.OwnActionGrace, 0, 15, 0.5f, "s", "A window that appears so soon after your click or key is one that you have opened yourself.");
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
                    var (title, help) = ($"{item.Program}  {(item.Times > 1 ? $"{item.Times} times" : "")}", $"{Words(item.Result)} at {item.Last:HH:mm}. {InterruptionAdvice.For(item.Program, item.Result)}");
                    if (item.Path.Length == 0) ui.Value(title, "", help: help);
                    else if (ui.RowButton(title, help, "Allow"))
                    {
                        settings.AllowedApps.Add(new AllowedApp { Name = item.Program, Process = item.Program, Path = item.Path });
                        changed = true;
                    }
                }
            }
        }
    }

    private static void DrawAllowed(Ui ui, ShieldSettings settings, ref bool changed)
    {
        using (ui.Card("Always welcome", "These programs may appear and take the keyboard while you race."))
        {
            for (var i = 0; i < settings.AllowedApps.Count; i++)
            {
                var allowed = settings.AllowedApps[i];
                using (ui.Scope(i.ToString()))
                {
                    if (!ui.RowButton(allowed.Name.Length > 0 ? allowed.Name : allowed.Process, allowed.Path, "Remove")) continue;
                    settings.AllowedApps.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
            if (!ui.Button("Add a program") || ui.Host.PickFile("Which program is always welcome?", "Programs|*.exe") is not { Length: > 0 } added) return;
            var name = Path.GetFileNameWithoutExtension(added);
            settings.AllowedApps.Add(new AllowedApp { Name = name, Process = name, Path = added });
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
