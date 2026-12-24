using Wsr.App.Guard;
using Wsr.App.Net;
using Wsr.App.Sound;
using Wsr.App.Windows;
using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Guard;
using Wsr.Core.Knowledge;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Audio;

namespace Wsr.App.Host;

/// <summary>
/// The one place that lists everything the app consists of. A new game, overlay, page or service is added here. Making the
/// parts starts nothing: no thread besides the worker, no connection, no device.
/// </summary>
internal sealed class Parts : IDisposable
{
    private readonly WinHttpWeb _web = new();

    /// <param name="folder">Settings, recordings and everything learned: of this Windows user or shared.</param>
    /// <param name="ownFolder">Logins: always of this Windows user.</param>
    /// <param name="demo">Play an invented race instead of looking for a game.</param>
    public Parts(AppHost app, string folder, string ownFolder, bool demo)
    {
        var secrets = new SecretStore(ownFolder);
        app.Offer<ISecretStore>(secrets);
        app.Offer<IWeb>(_web);

        var sound = new CoreAudio();
        app.Offer<ISpeaker>(new Speaker(sound));
        app.Offer<IMicrophone>(new Microphone(sound));
        app.Offer<ILocalVoice>(new LocalVoice(() => new WinRtVoices(), () => new SapiVoices()));

        Worker = new Worker();
        Overlays = new OverlayHost(AllOverlays.Create());
        IReadOnlyList<IGameReader> readers = demo ? [new DemoReader(DemoScript.Busy)] : [];
        Loop = new RaceLoop(readers, NoKnowledge.Instance, Worker, Overlays);

        var quiet = new QuietRace(app.Post, ownFolder);
        app.Offer<IQuietList>(quiet);
        var pages = new WebService(Loop, Overlays, secrets);
        app.Offer<IStreamPages>(pages);

        Pages = [new HomePage(), new StreamPage(), new QuietPage()];
        Services = [pages, quiet];
    }

    public Worker Worker { get; }
    public RaceLoop Loop { get; }
    public OverlayHost Overlays { get; }
    /// <summary>In the order of the menu.</summary>
    public IReadOnlyList<Page> Pages { get; }
    public IReadOnlyList<IAppService> Services { get; }

    /// <summary>After the services and the race thread: the worker still keeps what was learned.</summary>
    public void Dispose()
    {
        Worker.Dispose();
        _web.Dispose();
    }
}
