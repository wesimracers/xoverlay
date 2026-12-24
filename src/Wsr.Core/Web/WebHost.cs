using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Web;

/// <summary>
/// Keeps open what the settings ask for and nothing else: one small web server for this PC, and one for the home network,
/// which finds only the pit wall there. So switching the pit wall on or off never disturbs OBS.
/// </summary>
/// <param name="makePages">Called when the first page is wanted.</param>
/// <param name="homeAddress">Our address in the home network, null = none. May take a moment.</param>
public class WebHost(Func<WebPages> makePages, Func<IPAddress?> homeAddress, ISecretStore secrets) : IStreamPages, IDisposable
{
    private const string CodeName = "pit-wall-code";
    /// <summary>Without letters that look alike.</summary>
    private const string CodeLetters = "23456789abcdefghjkmnpqrstuvwxyz";
    private const int CodeLength = 10;
    /// <summary>The address in the home network changes with the router's mood, and right after Windows has started there is none yet.</summary>
    private const int LookAgainMs = 10_000;
    private readonly Lock _turn = new();
    private LocalServer? _here, _home;
    private (string Address, int Port) _herePlace, _homePlace;
    private byte[] _asked = [];
    private volatile AppSettings _wanted = new();
    private AppSettings? _applied;
    private volatile WebPages? _pages;
    private volatile string _hereProblem = "", _homeProblem = "", _phoneAddress = "", _code = "";
    private Timer? _lookAgain;
    private bool _ended;

    /// <summary>When something is in the way it tries again after this time.</summary>
    internal int TryAgainMs { get; init; } = 2000;

    /// <summary>Something is switched on.</summary>
    public bool On => IsWanted(_wanted.Stream);

    public string Problem => _hereProblem.Length > 0 ? _hereProblem : _homeProblem;

    /// <summary>OBS gets nothing at all. Otherwise a problem only concerns the pit wall.</summary>
    public bool ObsIsCutOff => _hereProblem.Length > 0;

    /// <summary>Pages open right now.</summary>
    public int Open => _pages?.Open ?? 0;

    public string PhoneAddress => _phoneAddress;

    public bool? CoverNow => _pages?.CoverNow;

    /// <summary>New settings, on the window thread. The rest happens elsewhere: finding the network takes a moment.</summary>
    public void Apply(AppSettings settings)
    {
        byte[] now = [.. JsonSerializer.SerializeToUtf8Bytes(settings.Stream, SettingsJson.Default.StreamSettings), .. JsonSerializer.SerializeToUtf8Bytes(settings.Look, SettingsJson.Default.LookSettings)];
        if (now.AsSpan().SequenceEqual(_asked)) return;
        (_asked, _wanted) = (now, settings);
        if (_pages is not null || On) Task.Run(Arrange);
    }

    /// <summary>After every frame, on the race thread. Costs nothing while everything is off.</summary>
    /// <param name="slower">1 = normal, higher = the app must save processor time.</param>
    public void Step(int slower)
    {
        if (_pages is not { } pages) return;
        pages.Slower = slower;
        pages.Step();
    }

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

    /// <summary>Opens and closes what is needed now. Comes back by itself while something is missing or may change.</summary>
    private void Arrange()
    {
        lock (_turn)
        {
            if (_ended) return;
            var wanted = _wanted;
            if (!IsWanted(wanted.Stream))
            {
                CloseAll();
                return;
            }
            try
            {
                OpenAll(wanted);
            }
            catch (Exception error)
            {
                Log.Error("web pages", error);
                _hereProblem = "The pages could not be started. The log says why.";
            }
            _lookAgain ??= new Timer(_ => Arrange());
            _lookAgain.Change(Problem.Length > 0 ? TryAgainMs : wanted.Stream.Phone.On ? LookAgainMs : Timeout.Infinite, Timeout.Infinite);
        }
    }

    private void OpenAll(AppSettings wanted)
    {
        var stream = wanted.Stream;
        var pages = _pages ??= makePages();
        if (_applied != wanted) pages.Apply(stream, wanted.Look);
        _applied = wanted;
        _hereProblem = KeepOpen(ref _here, ref _herePlace, stream.GarageCover || stream.Page.On ? "127.0.0.1" : "", stream.Port, pages.AnswerHere);

        var address = stream.Phone.On ? homeAddress()?.ToString() ?? "" : "";
        if (stream.Phone.On && _code.Length == 0) FindCode();
        _homeProblem = KeepOpen(ref _home, ref _homePlace, address, stream.Port, request => pages.AnswerHome(request, address, _code));
        if (stream.Phone.On && address.Length == 0) _homeProblem = "This PC is in no home network at the moment. The pit wall starts as soon as it is.";
        _phoneAddress = address.Length > 0 && _homeProblem.Length == 0 ? $"http://{address}:{stream.Port}/wall/{_code}" : "";
    }

    private void CloseAll()
    {
        // The last words to open pages depend on it: a cover that was switched off must not stay closed.
        _pages?.Apply(_wanted.Stream, _wanted.Look);
        Close(ref _here);
        Close(ref _home);
        _lookAgain?.Dispose();
        (_pages, _applied, _lookAgain) = (null, null, null);
        _hereProblem = _homeProblem = _phoneAddress = "";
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

    /// <summary>The code of last time, so the phone finds its page again. Otherwise a new one.</summary>
    private void FindCode()
    {
        try
        {
            _code = secrets.Read(CodeName) ?? "";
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
            secrets.Write(CodeName, _code);
        }
        catch (Exception error)
        {
            // It works until the app is closed. Then the phone has to scan again.
            Log.Error("keeping the pit wall code", error);
        }
    }

    public void Dispose()
    {
        lock (_turn)
        {
            _ended = true;
            CloseAll();
        }
        GC.SuppressFinalize(this);
    }
}
