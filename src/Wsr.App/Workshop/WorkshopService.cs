using Wsr.App.Host;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Workshop;

namespace Wsr.App.Workshop;

/// <summary>The workshop as one part of the app. As long as the driver wants nothing changed it does nothing and owns nothing.</summary>
internal sealed class WorkshopService(WorkshopDesk desk, BuildTools tools, Action<string, string, string> tells) : IAppService
{
    private bool _told;

    public string Name => WorkshopPage.Name;

    public ServiceState State => desk.State switch
    {
        { Step: WorkshopStep.Asks } => new(Health.Attention, "It has a question about your order."),
        { Step: WorkshopStep.Rests } => new(Health.Attention, "It asks whether it shall go on."),
        { Step: WorkshopStep.Ready, Powers.Length: > 0 } => new(Health.Attention, "Your change is ready. Look at it before it starts."),
        { Step: WorkshopStep.Ready } => new(Health.Good, "Your change is ready. It starts when you are out of the car."),
        { Step: not WorkshopStep.Idle } state => new(Health.Good, state.Text),
        _ when desk.Fresh is { } fresh => new(Health.Good, $"Your change is in: {fresh.Words}"),
        _ => ServiceState.Off with { Text = "" },
    };

    public void Apply(AppSettings settings)
    {
    }

    public void Check()
    {
        desk.Check();
        if (_told) return;
        _told = true;
        if (desk.Fresh is { } fresh) tells("Your change is in", fresh.Words, WorkshopPage.Name);
        else if (desk.Said.Length > 0) tells("Your last change is out again", desk.Said, WorkshopPage.Name);
    }

    public bool Handle(AppCommand command) => false;

    public void Dispose()
    {
        desk.Dispose();
        tools.Dispose();
    }
}
