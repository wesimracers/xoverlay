using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Core.Web;
using Wsr.Engineer.Talk;

namespace Wsr.App.Host;

/// <summary>
/// Pages for OBS and for a phone. Two small web servers that exist only while somebody wants them: one answers this PC,
/// the other the home network, which finds nothing but the pit wall there.
/// </summary>
internal sealed class WebService : IAppService, IStreamPages
{
    private const string CodeName = "pit-wall-code";
    /// <summary>Without letters that look alike.</summary>
    private const string CodeLetters = "23456789abcdefghjkmnpqrstuvwxyz";
    private const int CodeLength = 10;
    /// <summary>After a restart Windows can hold a port for a moment. The address of this PC changes rarely.</summary>
    private const int TryAgainMs = 2000, LookAgainMs = 10_000;
    private readonly RaceLoop _loop;
    private readonly OverlayHost _overlays;
    private readonly ISecretStore _secrets;
    private readonly Lock _turn = new();
    private LocalServer? _here, _home;
    private (string Address, int Port) _herePlace, _homePlace;
    private byte[] _applied = [];
    private volatile AppSettings _wanted = new();
    private volatile WebPages? _pages;
    private volatile string _hereProblem = "", _homeProblem = "", _phoneAddress = "", _code = "";
    private Timer? _lookAgain;
    private bool _ended;

    public WebService(RaceLoop loop, OverlayHost overlays, ISecretStore secrets)
    {
        (_loop, _overlays, _secrets) = (loop, overlays, secrets);
        loop.Watch(_ => Step());
    }

    public string Name => "Stream and phone";

    public string Problem => _hereProblem.Length > 0 ? _hereProblem : _homeProblem;

    public string PhoneAddress => _phoneAddress;

    public bool? CoverNow => _pages?.CoverNow;

    public ServiceState State => !IsWanted(_wanted.Stream) ? ServiceState.Off
        : Problem.Length > 0 ? new ServiceState(_hereProblem.Length > 0 ? ServiceHealth.Broken : ServiceHealth.Attention, Problem)
        : new ServiceState(ServiceHealth.Good, (_pages?.Open ?? 0) switch { 0 => "Ready, no page is open", 1 => "1 page is open", var open => $"{open} pages are open" });

    public void Apply(AppSettings settings)
    {
        byte[] now = [.. JsonSerializer.SerializeToUtf8Bytes(settings.Stream, SettingsJson.Default.StreamSettings), .. JsonSerializer.SerializeToUtf8Bytes(settings.Look, SettingsJson.Default.LookSettings)];
        if (now.AsSpan().SequenceEqual(_applied)) return;
        (_applied, _wanted) = (now, settings);
        if (_pages is null && !IsWanted(settings.Stream)) return;
        Task.Run(() => Arrange(changed: true));
    }

    public bool Handle(AppCommand command) => false;

    public void TestCover() => _pages?.TestCover();

    public void ShowExample() => _pages?.ShowExample();

    public void NewPhoneCode() => Task.Run(() =>
    {
        lock (_turn)
        {
            MakeCode();
            Close(ref _home);
        }
        Arrange();
    });

    private static bool IsWanted(StreamSettings stream) => stream.GarageCover || stream.Page.On || stream.Phone.On;

    private void Step()
    {
        if (_pages is not { } pages) return;
        pages.Slower = _overlays.Slower;
        pages.Step();
    }

    /// <summary>Opens and closes what is needed now. On a pool thread: finding the network takes a moment. Comes back by itself while something is missing or may change.</summary>
    private void Arrange(bool changed = false)
    {
        lock (_turn)
        {
            if (_ended) return;
            var stream = _wanted.Stream;
            if (!IsWanted(stream))
            {
                Close();
                return;
            }
            try
            {
                Open(stream, changed);
            }
            catch (Exception error)
            {
                Log.Error("web pages", error);
                _hereProblem = "The pages could not be started. The log says why.";
            }
            _lookAgain ??= new Timer(_ => Arrange());
            _lookAgain.Change(Problem.Length > 0 ? TryAgainMs : stream.Phone.On ? LookAgainMs : Timeout.Infinite, Timeout.Infinite);
        }
    }

    private void Open(StreamSettings stream, bool changed)
    {
        var pages = _pages;
        if (pages is null)
        {
            IRaceAccess race = _loop;
            _pages = pages = new WebPages(AllOverlays.Create, _overlays.Context, _loop.Post, () => race.Clock, () => _loop.GameRuns);
            changed = true;
        }
        if (changed) pages.Apply(stream, _wanted.Look);
        _hereProblem = KeepOpen(ref _here, ref _herePlace, stream.GarageCover || stream.Page.On ? "127.0.0.1" : "", stream.Port, pages.AnswerHere);

        // This address changes with the router's mood, and right after Windows has started there is none yet.
        var address = stream.Phone.On ? HomeNetwork.Address()?.ToString() ?? "" : "";
        if (stream.Phone.On && _code.Length == 0) FindCode();
        _homeProblem = KeepOpen(ref _home, ref _homePlace, address, stream.Port, request => pages.AnswerHome(request, address, _code));
        if (stream.Phone.On && address.Length == 0) _homeProblem = "This PC is in no home network at the moment. The pit wall starts as soon as it is.";
        _phoneAddress = address.Length > 0 && _homeProblem.Length == 0 ? $"http://{address}:{stream.Port}/wall/{_code}" : "";
    }

    /// <summary>The code of last time, so the phone finds its page again. Otherwise a new one.</summary>
    private void FindCode()
    {
        try
        {
            _code = _secrets.Read(CodeName) ?? "";
        }
        catch (Exception error)
        {
            Log.Error("reading the pit wall code", error);
        }
        if (_code.Length == 0) MakeCode();
    }

    private void MakeCode()
    {
        _code = RandomNumberGenerator.GetString(CodeLetters, CodeLength);
        try
        {
            _secrets.Write(CodeName, _code);
        }
        catch (Exception error)
        {
            // It works until the app is closed. Then the phone has to scan again.
            Log.Error("keeping the pit wall code", error);
        }
    }

    private void Close()
    {
        if (_pages is not { } pages) return;
        // The last words to open pages depend on it: a cover that was switched off must not stay closed.
        pages.Apply(_wanted.Stream, _wanted.Look);
        Close(ref _here);
        Close(ref _home);
        _pages = null;
        _loop.Post(pages.Dispose);
        _lookAgain?.Dispose();
        _lookAgain = null;
        _hereProblem = _homeProblem = _phoneAddress = "";
    }

    public void Dispose()
    {
        lock (_turn)
        {
            _ended = true;
            Close();
        }
    }

    /// <summary>Makes sure that a server is open at this address, or none if it is empty. Returns what is wrong, in words for the user.</summary>
    private static string KeepOpen(ref LocalServer? server, ref (string, int) place, string address, int port, Func<LocalRequest, LocalAnswer> answer)
    {
        if (server is not null && place == (address, port)) return "";
        Close(ref server);
        if (address.Length == 0) return "";
        try
        {
            server = new LocalServer(IPAddress.Parse(address), port, answer);
            place = (address, port);
            return "";
        }
        catch (SocketException error)
        {
            Log.Error($"opening port {port}", error);
            return error.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? $"Another program already uses port {port}, perhaps the old Overlay Manager. Close it and this starts by itself."
                : $"Windows does not let this app use port {port}. Choose another one on the page Stream and phone, and change the addresses in OBS.";
        }
    }

    private static void Close(ref LocalServer? server)
    {
        server?.Dispose();
        server = null;
    }
}
