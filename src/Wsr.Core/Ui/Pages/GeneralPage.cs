using Wsr.Core.Drawing;

namespace Wsr.Core.Ui.Pages;

/// <param name="Id">The account's own number (SID): names can change.</param>
public sealed record WindowsUser(string Id, string Name);

/// <param name="With">Ids of the others who use the same settings and laps. Empty = only mine.</param>
/// <param name="Logins">They also use the same sign-ins and keys.</param>
public sealed record Sharing(IReadOnlyList<string> With, bool Logins)
{
    public static readonly Sharing Nobody = new([], false);
}

/// <summary>Settings, laps and logins alone or together with other Windows users. The app implements it.</summary>
public interface IDataHome
{
    /// <summary>Other people with an account on this PC. Empty = nobody to share with, so nobody is asked.</summary>
    IReadOnlyList<WindowsUser> OtherUsers { get; }

    Sharing Now { get; }

    /// <summary>Does it. Returns in plain words what the driver must know or do next, empty when there is nothing.</summary>
    string Change(Sharing wish);
}

/// <summary>Start, sharing with other Windows users, limits, recording, about.</summary>
public sealed class GeneralPage : Page
{
    private static readonly (float, string)[] Processor = [(1, "1 %"), (2, "2 %"), (5, "5 %"), (10, "10 %"), (20, "20 %")];
    private static readonly (int, string)[] Memory = [(256, "256 MB"), (512, "512 MB"), (1024, "1 GB"), (2048, "2 GB"), (4096, "4 GB"), (8192, "8 GB")];
    private static readonly (int, string)[] Disk = [(500, "500 MB"), (1000, "1 GB"), (2000, "2 GB"), (5000, "5 GB"), (10000, "10 GB"), (50000, "50 GB")];
    private string _sharingNote = "";

    public override string Title => "General";
    public override int Icon => Shapes.Gear;
    public override double RefreshEvery => 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        var settings = app.Settings;
        ui.PageTitle("General");
        var changed = false;
        using (ui.Card())
            changed |= ui.Toggle("Start with Windows", ref settings.General.StartWithWindows, "It sleeps beside the Windows clock until a game runs.");
        DrawSharing(ui, app);
        using (ui.Card("Limits", "The game always comes first."))
        {
            changed |= ui.Choice("Processor", ref settings.Limits.MaxCpuPercent, Ui.OrNow(Processor, settings.Limits.MaxCpuPercent, "0.# \\%"), $"Now {app.Status.CpuPercent:F1} %. Above the limit the overlays update less often.");
            changed |= ui.Choice("Memory", ref settings.Limits.MaxMemoryMb, Ui.OrNow(Memory, settings.Limits.MaxMemoryMb, "0 MB"), $"{(app.Status.MemoryMb > 0 ? $"Now {app.Status.MemoryMb:F0} MB. " : "")}Above the limit the app gives back what it can spare.");
        }
        using (ui.Card("Recording"))
        {
            changed |= ui.Toggle("Keep the data of my races", ref settings.Recording.On, "Only on this PC. The review, the engineer and everything the app learns need it.");
            if (settings.Recording.On) changed |= ui.Choice("Use at most", ref settings.Recording.MaxTotalMb, Ui.OrNow(Disk, settings.Recording.MaxTotalMb, "0 MB"), "The oldest races go first.");
        }
        using (ui.Card("About"))
        {
            ui.Value("Version", typeof(GeneralPage).Assembly.GetName().Version?.ToString(3) ?? "", help: "Free for everybody and open source (MIT licence). The engineer is an AI, and so are its voices.");
            if (ui.Button("Project page", ButtonLook.Quiet)) ui.Host.OpenLink("https://github.com/wesimracers/xoverlay");
            if (ui.More())
            {
                if (ui.Row("First start", "All its questions once more. It can also import the settings of Overlay Manager and InputForge.", 110, out var place)
                    && ui.ButtonAt(place.Inset(0, (place.Height - ui.Px(32)) / 2), "Ask again"))
                {
                    settings.General.FirstRunDone = false;
                    changed = true;
                }
                changed |= ui.Toggle("Write everything down", ref settings.Limits.Debug, "A detailed diary for finding a fault. Never names, keys or chat.");
            }
        }
        if (changed) app.Save(ui.SameStep);
    }

    private void DrawSharing(Ui ui, IAppModel app)
    {
        var home = app.Service<IDataHome>();
        if (home.OtherUsers.Count == 0) return;
        using var card = ui.Card("Other Windows users of this PC", "Whoever you share with has the same overlays, buttons and learned laps as you.");
        var now = home.Now;
        foreach (var user in home.OtherUsers)
        {
            var on = now.With.Contains(user.Id);
            if (ui.Toggle($"Share with {user.Name}", ref on)) _sharingNote = home.Change(now with { With = on ? [.. now.With, user.Id] : [.. now.With.Where(id => id != user.Id)] });
        }
        var logins = now.Logins;
        if (now.With.Count > 0 && ui.Toggle("Share sign-ins and keys too", ref logins, "Then they also use your AI credit. Twitch is never shared.")) _sharingNote = home.Change(now with { Logins = logins });
        if (_sharingNote.Length > 0) ui.Notice(_sharingNote, UiTheme.Accent, Shapes.Info);
    }
}
