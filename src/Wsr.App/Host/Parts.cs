using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Overlays;
using Wsr.Core.Setup;
using Wsr.Core.Ui;

namespace Wsr.App.Host;

/// <summary>The one place that lists everything the app consists of. A new game, overlay, page or service is added here.</summary>
internal sealed record Parts(Worker Worker, RaceLoop Loop, OverlayHost Overlays, IReadOnlyList<Overlay> AllOverlays, IReadOnlyList<Page> Pages, IReadOnlyList<IAppService> Services)
{
    /// <param name="demo">Play an invented race instead of looking for a game.</param>
    public static Parts Create(AppHost app, string folder, bool demo)
    {
        var overlays = Core.Overlays.AllOverlays.Create();
        IReadOnlyList<IGameReader> readers = demo ? [new Core.Demo.DemoReader(Core.Demo.DemoScript.Busy)] : [];
        var host = new OverlayHost(overlays);
        var worker = new Worker();
        var loop = new RaceLoop(readers, NoKnowledge.Instance, worker, host);
        var quiet = new Guard.QuietRace(app.Post, folder);
        app.Offer<Core.Guard.IQuietList>(quiet);
        var lab = new SetupLab(NoKnowledge.Instance, new NoCars(), worker);
        loop.Watch(lab.Follow);
        app.Offer(lab);
        IReadOnlyList<Page> pages = [new Core.Ui.Pages.HomePage(), new Core.Ui.Pages.SetupPage(), new Core.Ui.Pages.QuietPage()];
        return new Parts(worker, loop, host, overlays, pages, [new SetupService(lab), quiet]);
    }

    /// <summary>Until the car library is joined.</summary>
    private sealed class NoCars : ICarLibrary
    {
        public CarFacts? Find(string carPath) => null;
    }
}
