using Wsr.App.Games;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.History;
using Wsr.Core.Overlays;
using Wsr.Core.Recording;
using Wsr.Core.Setup;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Engineer.Talk;

namespace Wsr.App.Host;

/// <summary>The one place that lists everything the app consists of. A new game, overlay, page or service is added here.</summary>
internal sealed record Parts(Worker Worker, RaceLoop Loop, OverlayHost Overlays, IReadOnlyList<Overlay> AllOverlays, IReadOnlyList<Page> Pages, IReadOnlyList<IAppService> Services)
{
    /// <param name="demo">Play an invented race instead of looking for a game.</param>
    /// <param name="replay">Play this recording instead, in real time.</param>
    public static Parts Create(AppHost app, string folder, bool demo, string? replay)
    {
        var overlays = Core.Overlays.AllOverlays.Create();
        var worker = new Worker();
        ICarLibrary cars = NoCars.Instance;
        var iRacing = new IRacingReader(new SharedMemory(IRacingReader.MemoryName, IRacingReader.EventName), cars, worker, AppIni.UsualPlace);
        var played = replay is null ? null : new ReplayReader(replay) { RealTime = true };
        IReadOnlyList<IGameReader> readers = played is not null ? [played] : demo ? [new Core.Demo.DemoReader(Core.Demo.DemoScript.Busy)] : [iRacing];
        var host = new OverlayHost(overlays);
        // What is played teaches nothing about the driver: it gets a memory of its own.
        var memory = new RaceMemory(demo || played is not null ? Path.Combine(folder, "demo") : folder, worker);
        var loop = new RaceLoop(readers, memory.Recorder.Listen(played?.Knowledge ?? memory.Knowledge), worker, host);
        var recording = new RecordingService(memory, loop, host);
        app.Offer<IPastRaces>(memory);
        var quiet = new Guard.QuietRace(app.Post, folder);
        app.Offer<Core.Guard.IQuietList>(quiet);
        app.Offer<IPitCommands>(new IRacingPitCommands(loop));
        app.Offer<ITelemetryFiles>(new IbtFiles(IbtFiles.UsualPlace, cars, worker));
        var lab = new SetupLab(memory.Knowledge, cars, worker);
        loop.Watch(lab.Follow);
        app.Offer(lab);
        IReadOnlyList<Page> pages = [new HomePage(), new SetupPage(), new RacesPage(), new QuietPage()];
        return new Parts(worker, loop, host, overlays, pages, [recording, new SetupService(lab), quiet, new IRacingTelemetry(iRacing, worker, app.Post, folder)]);
    }
}
