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
    private readonly CarNames _names;
    private readonly Lazy<string> _installed = new(FindUserData);

    public LmuGame(IKnowledge knowledge, IWorker worker, IWeb web, ICarLibrary? cars = null)
    {
        _names = new CarNames(knowledge);
        _page = new LmuPage(web, Now);
        _reader = new LmuReader(new LmuMemory(LmuReader.MemoryName), new LmuMemory(LmuReader.GateName), worker, Now, _page, _names, cars);
        var (instruments, timing, rules) = (new LmuMemory(RFactor2Reader.InstrumentMemory), new LmuMemory(RFactor2Reader.TimingMemory), new LmuMemory(RFactor2Reader.RulesMemory));
        Readers = [_reader, new RFactor2Reader(instruments, timing, rules, Now, cars)];
        Recordings = RecordingsBy(worker);
    }

    public IReadOnlyList<IGameReader> Readers { get; }

    public ITelemetryFiles Recordings { get; }

    /// <summary>LMU's folder "UserData", empty when the game is not on this PC. Any thread.</summary>
    public string UserData => _reader.UserData is { Length: > 0 } folder ? folder : _installed.Value;

    /// <summary>The same without the running game: where Steam has installed it.</summary>
    public static string FindUserData() => LmuFolder.Find(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", "") as string ?? "");

    /// <summary>The same recordings, read by another thread.</summary>
    public ITelemetryFiles RecordingsBy(IWorker worker) => new LmuRecording(() => UserData, _names, worker, () => _reader.Driving);

    public string Name => "Forecast in Le Mans Ultimate";
    public string Page => "Race";

    /// <summary>Most have never switched it on: then it is not worth a place on Home.</summary>
    public ServiceState State => !_page.On ? ServiceState.Off with { Text = "" } : _page.State is { Length: > 0 } text ? new ServiceState(_page.Works ? ServiceHealth.Good : ServiceHealth.Attention, text)
        : new ServiceState(ServiceHealth.Waiting, "It is read when you are in the garage.");

    public void Apply(AppSettings settings) => _page.On = settings.Race.LmuLocalPage;

    public bool Handle(AppCommand command) => false;

    /// <summary>The readers belong to the race loop.</summary>
    public void Dispose()
    {
    }

    private static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}
