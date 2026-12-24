using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Overlays;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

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
        var missing = new NotConnectedYet();
        app.Offer<IDesktop>(new Desktop());
        app.Offer<IOldApps>(new OldApps(NotConnectedYet.ReadInputForge, NotConnectedYet.KeepMarks));
        app.Offer<IEngineerDesk>(missing);
        app.Offer<IPlanSignIn>(missing);
        app.Offer<IDataHome>(missing);
        app.Offer<ISecretStore>(missing);
        IReadOnlyList<Page> pages = [new FirstRunPage(), new HomePage(), new OverlaysPage(), new LookPage(), new RacePage(), new EngineerPage(), new QuietPage(), new GeneralPage()];
        return new Parts(worker, loop, host, overlays, pages, [quiet]);
    }
}
