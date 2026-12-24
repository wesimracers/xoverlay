using System.Diagnostics;
using Microsoft.Win32;
using Wsr.App.Host;
using Wsr.Core.Games;
using Wsr.Core.Games.Lmu;
using Wsr.Core.Games.RFactor2;
using Wsr.Core.Knowledge;
using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.App.Games;

/// <summary>
/// Everything of Le Mans Ultimate and rFactor 2: the two readers, LMU's own recordings, and the page LMU serves on this PC. As
/// a service it is only the page: that is the one part the driver can switch.
/// </summary>
internal sealed class LmuGame : IAppService
{
    private readonly LmuPage _page;
    private readonly LmuReader _reader;
    private readonly Lazy<string> _installed = new(() => LmuFolder.Find(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", "") as string ?? ""));

    public LmuGame(IKnowledge knowledge, IWorker worker, IWeb web, ICarLibrary? cars = null)
    {
        var names = new CarNames(knowledge);
        _page = new LmuPage(web, Now);
        _reader = new LmuReader(new LmuMemory(LmuReader.MemoryName), new LmuMemory(LmuReader.GateName), worker, Now, _page, names, cars);
        Readers = [_reader, new RFactor2Reader(new LmuMemory(RFactor2Reader.InstrumentMemory), new LmuMemory(RFactor2Reader.TimingMemory), new LmuMemory(RFactor2Reader.RulesMemory), Now, cars)];
        Recordings = new LmuRecording(() => _reader.UserData is { Length: > 0 } folder ? folder : _installed.Value, names, worker);
    }

    public IReadOnlyList<IGameReader> Readers { get; }

    public ITelemetryFiles Recordings { get; }

    public string Name => "LMU's local page";

    public ServiceState State => !_page.On ? ServiceState.Off : _page.State is { Length: > 0 } text ? new ServiceState(ServiceHealth.Good, text) : new ServiceState(ServiceHealth.Waiting, "Asks LMU for the rain forecast and the pit stop times when you are in the garage.");

    public void Apply(AppSettings settings) => _page.On = settings.Race.LmuLocalPage;

    public bool Handle(AppCommand command) => false;

    /// <summary>The readers belong to the race loop.</summary>
    public void Dispose()
    {
    }

    private static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}
