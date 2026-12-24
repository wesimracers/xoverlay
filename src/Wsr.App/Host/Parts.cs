using Wsr.App.Games;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Knowledge;
using Wsr.Core.Overlays;
using Wsr.Core.Setup;
using Wsr.Core.Ui;
using Wsr.Engineer.Talk;

namespace Wsr.App.Host;

/// <summary>The one place that lists everything the app consists of. A new game, overlay, page or service is added here.</summary>
internal sealed record Parts(Worker Worker, RaceLoop Loop, OverlayHost Overlays, IReadOnlyList<Overlay> AllOverlays, IReadOnlyList<Page> Pages, IReadOnlyList<IAppService> Services)
{
    /// <param name="demo">Play an invented race instead of looking for a game.</param>
    public static Parts Create(AppHost app, string folder, bool demo)
    {
        var overlays = Core.Overlays.AllOverlays.Create();
        var worker = new Worker();
        ICarLibrary cars = NoCars.Instance;
        var iRacing = new IRacingReader(new SharedMemory(IRacingReader.MemoryName, IRacingReader.EventName), cars, worker, AppIni.UsualPlace);
        IReadOnlyList<IGameReader> readers = demo ? [new Core.Demo.DemoReader(Core.Demo.DemoScript.Busy)] : [iRacing];
        var host = new OverlayHost(overlays);
        var loop = new RaceLoop(readers, NoKnowledge.Instance, worker, host);
        var quiet = new Guard.QuietRace(app.Post, folder);
        app.Offer<Core.Guard.IQuietList>(quiet);
        app.Offer<IPitCommands>(new IRacingPitCommands(loop));
        app.Offer<ITelemetryFiles>(new IbtFiles(IbtFiles.UsualPlace, cars, worker));
        IReadOnlyList<Page> pages = [new Core.Ui.Pages.HomePage(), new Core.Ui.Pages.QuietPage()];
        return new Parts(worker, loop, host, overlays, pages, [quiet, new IRacingTelemetry(iRacing, worker, app.Post, folder)]);
    }
}
