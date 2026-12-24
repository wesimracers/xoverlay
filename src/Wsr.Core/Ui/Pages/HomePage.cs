using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>The state of everything at a glance, and the two things people open the window for.</summary>
public sealed class HomePage : Page
{
    public override string Title => "Home";
    public override int Icon => Shapes.Gauge;
    public override double RefreshEvery => 1;

    public override void Draw(Ui ui, IAppModel app)
    {
        var status = app.Status;
        ui.PageTitle("Home");
        if (status.Problem.Length > 0) ui.Notice(status.Problem, UiTheme.Warn, Shapes.Warning);
        using (ui.Card(status.Connected ? status.Game : "Waiting for a game"))
        {
            ui.Value("Track", status.Track.Length > 0 ? status.Track : "--");
            ui.Value("Session", status.Session.Length > 0 ? status.Session : "--");
            ui.Value("Car", status.Car.Length > 0 ? status.Car : "--");
        }
        using (ui.Card("This app"))
        {
            ui.Value("Processor", $"{status.CpuPercent:F2} %");
            ui.Value("Memory", $"{status.MemoryMb:F0} MB");
            foreach (var part in status.Parts) ui.Value(part.Name, part.Text, ColorOf(part.Health));
        }
        if (ui.Button("Move overlays on screen", ButtonLook.Primary)) app.Do(new AppCommand(CommandKind.EditLayout));
    }

    private static Rgba ColorOf(Health health) => health switch
    {
        Health.Good => UiTheme.Good,
        Health.Attention or Health.Waiting => UiTheme.Warn,
        Health.Broken => UiTheme.Bad,
        _ => UiTheme.Off,
    };
}
