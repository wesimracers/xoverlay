using Wsr.Core.Drawing;
using Wsr.Core.Model;

namespace Wsr.Core.Ui.Pages;

/// <summary>The car that is driven, or was driven last: what is known about it, his own facts and its manuals.</summary>
public sealed class CarPage : Page
{
    private readonly CarPanel _panel = new();
    private (Sim Sim, string Path, string Name) _car = (Sim.None, "", "");

    public override string Title => "Car";
    public override int Icon => Shapes.Car;
    /// <summary>He may be writing in his own file beside this window.</summary>
    public override double RefreshEvery => 2;

    public override void Draw(Ui ui, IAppModel app)
    {
        if (app.Status is { CarPath.Length: > 0 } now) _car = (now.Sim, now.CarPath, now.Car);
        ui.PageTitle("Car", _car.Path.Length > 0 ? "What the app knows about your car, and what you know better." : "Get into a car, and what the app knows about it stands here.");
        _panel.Draw(ui, app, _car.Sim, _car.Path, _car.Name);
    }
}
