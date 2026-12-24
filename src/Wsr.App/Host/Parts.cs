using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Overlays;
using Wsr.Core.Ui;

namespace Wsr.App.Host;

/// <summary>The one place that lists everything the app consists of. A new game, overlay, page or service is added here.</summary>
internal sealed record Parts(RaceLoop Loop, OverlayHost Overlays, IReadOnlyList<Overlay> AllOverlays, IReadOnlyList<Page> Pages, IReadOnlyList<IAppService> Services)
{
    /// <param name="demo">Play an invented race instead of looking for a game.</param>
    public static Parts Create(AppHost app, string folder, bool demo)
    {
        var overlays = Core.Overlays.AllOverlays.Create();
        IReadOnlyList<IGameReader> readers = demo ? [new Core.Demo.DemoReader(Core.Demo.DemoScript.Busy)] : [];
        var host = new OverlayHost(overlays);
        var loop = new RaceLoop(readers, NoKnowledge.Instance, host);
        var buttons = new ButtonService(app, app.Post, readers.SelectMany(reader => reader.ProcessNames.Select(name => (name, reader.Sim))));
        app.Offer<Core.Buttons.IButtonDesk>(buttons);
        loop.Watch(buttons.Follow);
        IReadOnlyList<Page> pages = [new Core.Ui.Pages.HomePage(), new Core.Ui.Pages.ButtonsPage()];
        return new Parts(loop, host, overlays, pages, [buttons]);
    }
}
