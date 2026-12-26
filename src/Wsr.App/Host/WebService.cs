using Wsr.App.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Ui;
using Wsr.Core.Util;
using Wsr.Core.Web;
using Wsr.Engineer.Talk;

namespace Wsr.App.Host;

/// <summary>The pages for OBS and for a phone, fed by the race thread.</summary>
internal sealed class WebService : WebHost, IAppService
{
    public WebService(RaceLoop loop, OverlayHost overlays, ISecretStore secrets)
        : base(() => new WebPages(AllOverlays.Create, overlays.Context, loop.Post, () => ((IRaceAccess)loop).Clock, () => loop.GameRuns, () => overlays.Past), HomeNetwork.Address, secrets, PortHolder.Of) =>
        loop.DrawAlong(() => Step(overlays.Slower));

    public string Name => "Stream and phone";

    public ServiceState State => !On ? ServiceState.Off
        : Problem.Length > 0 ? new ServiceState(ObsIsCutOff ? Health.Broken : Health.Attention, Problem)
        : new ServiceState(Health.Good, Open switch { 0 => "Ready, no page is open", 1 => "1 page is open", var open => $"{open} pages are open" });

    public bool NeedsEveryFrame => On;

    public bool Handle(AppCommand command) => false;
}
