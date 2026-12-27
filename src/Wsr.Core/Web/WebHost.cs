using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Wsr.Core.Chat;
using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Web;

/// <summary>
/// Keeps open what the settings ask for and nothing else: one small web server for this PC, and one for the home network,
/// which finds only the pit wall and the sign on the door there. So switching these on or off never disturbs OBS.
/// </summary>
/// <param name="makePages">Called when the first page is wanted.</param>
/// <param name="homeAddress">Our address in the home network, null = none. May take a moment.</param>
/// <param name="holderOf">The name of the program that has a port, empty when nobody knows.</param>
public class WebHost(Func<WebPages> makePages, Func<IPAddress?> homeAddress, ISecretStore secrets, Func<int, string>? holderOf = null) : IStreamPages, IDisposable
{
    private const string WallName = "pit-wall-code", DoorName = "door-code";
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
    private volatile string _hereProblem = "", _homeProblem = "", _phoneAddress = "", _doorAddress = "", _wallCode = "", _doorCode = "";
    private Timer? _lookAgain;
    private bool _ended;

    /// <summary>When something is in the way it tries again after this time.</summary>
    internal int TryAgainMs { get; init; } = 2000;

    /// <summary>The last trouble with the port that stands in the diary, empty = it is open.</summary>
    private string _told = "";

    /// <summary>Something is switched on.</summary>
    public bool On => IsWanted(_wanted.Stream);

    public string Problem => _hereProblem.Length > 0 ? _hereProblem : _homeProblem;

    /// <summary>OBS gets nothing at all. Otherwise a problem only concerns the phones.</summary>
    public bool ObsIsCutOff => _hereProblem.Length > 0;

    /// <summary>Pages open right now.</summary>
    public int Open => _pages?.Open ?? 0;

    public string PhoneAddress => _phoneAddress;

    public string DoorAddress => _doorAddress;

    public IReadOnlyList<string> DoorSays => _pages?.DoorSays ?? [];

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

    /// <summary>The overlays that viewers get, for OBS. None while the pages are off.</summary>
    public Task<IReadOnlyList<ViewerPicture>> MeasureAsync() => _pages is { } pages ? pages.MeasureAsync() : Task.FromResult<IReadOnlyList<ViewerPicture>>([]);

    public void NewPhoneCode() => Task.Run(() =>
    {
        lock (_turn)
        {
            _wallCode = MakeCode(WallName);
            Close(ref _home);
        }
        Arrange();
    });

    public void NewDoorCode() => Task.Run(() =>
    {
        lock (_turn) _doorCode = MakeCode(DoorName);
        Arrange();
    });

    private static bool IsWanted(StreamSettings stream) => stream.GarageCover || stream.Page.On || ForPhones(stream);

    private static bool ForPhones(StreamSettings stream) => stream.Phone.On || stream.Door;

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
            _lookAgain.Change(Problem.Length > 0 ? TryAgainMs : ForPhones(wanted.Stream) ? LookAgainMs : Timeout.Infinite, Timeout.Infinite);
        }
    }

    private void OpenAll(AppSettings wanted)
    {
        var stream = wanted.Stream;
        var pages = _pages ??= makePages();
        if (_applied != wanted) pages.Apply(stream, wanted.Look);
        _applied = wanted;
        _hereProblem = KeepOpen(ref _here, ref _herePlace, stream.GarageCover || stream.Page.On ? "127.0.0.1" : "", stream.Port, pages.AnswerHere);

        var address = ForPhones(stream) ? homeAddress()?.ToString() ?? "" : "";
        // The sign on the door may keep the server, but nobody goes on looking at a pit wall that was switched off.
        if (!stream.Phone.On && _phoneAddress.Length > 0) Close(ref _home);
        if (stream.Phone.On && _wallCode.Length == 0) _wallCode = FindCode(WallName);
        if (stream.Door && _doorCode.Length == 0) _doorCode = FindCode(DoorName);
        _homeProblem = KeepOpen(ref _home, ref _homePlace, address, stream.Port, request => pages.AnswerHome(request, address, _wanted.Stream.Phone.On ? _wallCode : "", _wanted.Stream.Door ? _doorCode : ""));
        if (ForPhones(stream) && address.Length == 0) _homeProblem = "This PC is in no home network at the moment. The pages for your phones start as soon as it is.";
        var home = address.Length > 0 && _homeProblem.Length == 0 ? $"http://{address}:{stream.Port}" : "";
        (_phoneAddress, _doorAddress) = (home.Length > 0 && stream.Phone.On ? $"{home}/wall/{_wallCode}" : "", home.Length > 0 && stream.Door ? $"{home}/door/{_doorCode}" : "");
    }

    private void CloseAll()
    {
        // The last words to open pages depend on it: a cover that was switched off must not stay closed.
        _pages?.Apply(_wanted.Stream, _wanted.Look);
        Close(ref _here);
        Close(ref _home);
        _lookAgain?.Dispose();
        (_pages, _applied, _lookAgain) = (null, null, null);
        _hereProblem = _homeProblem = _phoneAddress = _doorAddress = "";
    }

    /// <summary>Makes sure that a server is open at this address, or none if it is empty. Returns what is wrong, in words for the user.</summary>
    private string KeepOpen(ref LocalServer? server, ref (string, int) place, string address, int port, Func<LocalRequest, LocalAnswer> answer)
    {
        if (server is not null && place == (address, port)) return "";
        Close(ref server);
        if (address.Length == 0) return "";
        try
        {
            server = new LocalServer(IPAddress.Parse(address), port, answer);
            place = (address, port);
            if (_told.Length > 0) Log.Info($"port {port} is open now");
            _told = "";
            return "";
        }
        catch (SocketException error) when (error.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            var holder = holderOf?.Invoke(port) ?? "";
            Tell($"port {port} is taken by {(holder.Length > 0 ? holder : "another program")}: the pages for OBS and phones wait until it is free");
            return $"{(holder.Length > 0 ? $"{holder} already uses port {port}" : $"Another program already uses port {port}, perhaps the old Overlay Manager")}. Close it and this starts by itself.";
        }
        catch (SocketException error)
        {
            Tell($"Windows does not let this app use port {port} ({error.SocketErrorCode})");
            return $"Windows does not let this app use port {port}. Choose another one on the page Stream and phone, and change the addresses in OBS.";
        }
    }

    /// <summary>It is tried again every minute, for hours when nobody cares. In the diary the same thing stands once.</summary>
    private void Tell(string trouble)
    {
        if (trouble != _told) Log.Warn(trouble);
        _told = trouble;
    }

    private static void Close(ref LocalServer? server)
    {
        server?.Dispose();
        server = null;
    }

    /// <summary>The code of last time, so the phone finds its page again. Otherwise a new one.</summary>
    private string FindCode(string name)
    {
        try
        {
            if (secrets.Read(name) is { Length: > 0 } known) return known;
        }
        catch (Exception error)
        {
            Log.Error($"reading {name}", error);
        }
        return MakeCode(name);
    }

    private string MakeCode(string name)
    {
        var code = RandomNumberGenerator.GetString(CodeLetters, CodeLength);
        try
        {
            secrets.Write(name, code);
        }
        catch (Exception error)
        {
            // It works until the app is closed. Then the phone has to scan again.
            Log.Error($"keeping {name}", error);
        }
        return code;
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
