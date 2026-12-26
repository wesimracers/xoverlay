using Wsr.App.Host;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Workshop;

namespace Wsr.App.Workshop;

/// <summary>The workshop as one part of the app. As long as the driver wants nothing changed it does nothing and owns nothing.</summary>
/// <param name="tells">For a driver who does not look at the page: a title, the words, and the name of the page.</param>
internal sealed class WorkshopService(WorkshopDesk desk, BuildTools tools, ClaudeCode code, Func<bool> drives, Action<string, string, string> tells) : IAppService
{
    /// <summary>Seconds. A program that has just started needs a moment until it has a voice.</summary>
    private const int Settles = 6;
    private int _seconds;
    private string _told = "";

    public string Name => WorkshopPage.Name;

    public ServiceState State => desk.State switch
    {
        { Step: WorkshopStep.Asks } => new(Health.Attention, "It has a question about your order."),
        { Step: WorkshopStep.Rests } => new(Health.Attention, "It asks whether it shall go on."),
        { Step: WorkshopStep.Ready, Powers.Length: > 0 } => new(Health.Attention, "Your change can do something new. Look at it before it runs."),
        { Step: WorkshopStep.Ready } => new(Health.Good, "Your change is ready. It starts when you are out of the car."),
        { Step: not WorkshopStep.Idle } state => new(Health.Good, state.Text),
        _ when desk.Fresh is { } fresh => new(Health.Good, $"Your change is in: {fresh.Words}"),
        _ => ServiceState.Off with { Text = "" },
    };

    public void Apply(AppSettings settings)
    {
        // He may order something by voice before he has seen the page.
        if (settings.Engineer.WorkshopWorker == WorkshopWorker.ClaudeCode) code.Look();
    }

    public void Check()
    {
        desk.Check();
        if (_seconds++ < Settles || drives()) return;
        var (title, words) = desk.State switch
        {
            { Step: WorkshopStep.Asks } state => ("Your workshop has a question", state.Text),
            { Step: WorkshopStep.Rests } state => ("Shall your workshop go on?", state.Text),
            { Step: WorkshopStep.Ready, Powers.Length: > 0 } state => ("Look at your change before it runs", state.Text),
            { Step: WorkshopStep.Idle } => desk.Fresh is { } fresh ? ("Your change is in", fresh.Words) : ("Your workshop", desk.Said),
            _ => ("", ""),
        };
        if (words.Length == 0 || words == _told) return;
        tells(title, _told = words, WorkshopPage.Name);
    }

    public bool Handle(AppCommand command) => false;

    public void Dispose()
    {
        desk.Dispose();
        tools.Dispose();
    }
}
