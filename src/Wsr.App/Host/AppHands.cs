using Wsr.Core.Knowledge;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Engineer.Talk;

namespace Wsr.App.Host;

/// <summary>
/// The settings, his notes and the workshop, for a brain that does what the driver has asked it for. Everything happens on the window's thread, as if he had clicked. The hands are
/// made when somebody needs them for the first time.
/// </summary>
internal sealed class AppHands(IAppModel app, Action<Action> post, Func<IWorkshopDesk> workshop, DriverBook notes) : IAppHands
{
    private const int MostFound = 14;
    private Hands? _hands;

    private Hands Hands => _hands ??= new Hands(Hands.Pages(), app);

    public Task<(IReadOnlyList<PageSetting> Found, string Places)> FindAsync(string words, CancellationToken stop) =>
        OnWindow(() => Hands.Find(words, MostFound) is { Count: > 0 } found ? (found, "") : ((IReadOnlyList<PageSetting>)[], Hands.Places()), stop);

    public Task<string> ListAsync(CancellationToken stop) => OnWindow(() => AppTools.List(Hands.All()), stop);

    public Task<PageChange> SetAsync(string id, string value, CancellationToken stop) => OnWindow(() => Hands.Set(id, value), stop);

    public Task<string> OrderAsync(string wish, string said, CancellationToken stop) => OnWindow(() =>
    {
        var desk = workshop();
        switch (desk.State.Step)
        {
            // He has heard its question, or read it, and this is the answer.
            case WorkshopStep.Asks: desk.Answer(said); return "";
            case WorkshopStep.Idle when desk.Worker.Length == 0: return "Nobody can do it: choose on the page Workshop who does the work.";
            case WorkshopStep.Idle: desk.Order(wish, withReport: true, said); return "";
            default: return $"The workshop is still at work on his last wish: {desk.State.Text}";
        }
    }, stop);

    public Task<string> RememberAsync(string note, string instead, CancellationToken stop) => OnWindow(() => notes.Write(note, instead), stop);

    private Task<T> OnWindow<T>(Func<T> work, CancellationToken stop)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        post(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception error)
            {
                done.SetException(error);
            }
        });
        return done.Task.WaitAsync(stop);
    }
}
