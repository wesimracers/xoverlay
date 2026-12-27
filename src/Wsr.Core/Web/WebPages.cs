using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Chat;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Core.Web;

/// <summary>
/// The pages of the app: garage cover and overlays for OBS on this PC, the pit wall and the sign on the door for phones at
/// home. They only look. The race thread draws, and only what an open page shows; the network does the rest.
/// </summary>
public sealed class WebPages
{
    private const double ExampleSeconds = 600, TestSeconds = 10;
    /// <summary>The sign asks every ten seconds. Whoever is silent for so long is gone.</summary>
    private const double SignIsGone = 25;
    private const string Live = "live";

    /// <summary>Lets OBS open a page that it has seen before while this app is not running yet. The page then waits for us, and the garage stays covered.</summary>
    private static readonly LocalAnswer Worker = LocalAnswer.Text("onfetch = e => { if (e.request.mode === 'navigate') e.respondWith(fetch(e.request).catch(() => caches.match(e.request.url))); };", "text/javascript; charset=utf-8");
    private static readonly LocalAnswer Refused = LocalAnswer.Text("Not allowed", "text/plain; charset=utf-8", 403), NotAPage = LocalAnswer.Text("Not a page", "text/plain; charset=utf-8", 426);

    /// <summary>
    /// The page of the old Overlay Manager has the same address and asks for this. It may still be open in OBS when the driver
    /// changes to this app, and without an answer it would show the garage. So it closes, and says what to do.
    /// </summary>
    private static readonly LocalAnswer OldPage = LocalAnswer.Text("""{"show":true,"show_label":true,"label":"Refresh this source in OBS","bg":"#0E1116","fg":"#F2F4F7"}""", "application/json; charset=utf-8");

    private static readonly LocalAnswer Closed = LocalAnswer.Text("""
        <!DOCTYPE html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><meta http-equiv="refresh" content="30"><title>wesimracers</title>
        <body style="background:#0E1116;color:#C6CDD8;font:18px sans-serif;text-align:center;padding:20vh 8vw">This page is switched off, or it has a new address. If it stays away, scan the code in wesimracers again.</body></html>
        """, status: 404);

    private readonly OverlayContext _driver;
    private readonly Action<Action> _post;
    private readonly Func<double> _clock;
    private readonly Func<bool> _gameRuns;
    private readonly Func<OverlayContext?>? _past;
    private readonly Action _step;
    private readonly WebPage _garagePage = new("garage.html"), _overlayPage = new("overlays.html"), _doorPage = new("door.html");
    private readonly WebOutput _viewers, _phone;
    private readonly List<WebReader> _garage = [];
    private readonly GarageGuard _guard = new();
    private readonly DoorSign _door = new();
    private volatile StreamSettings _settings = new();
    private volatile IReadOnlyList<string> _doorSays = [];
    private double _doorAsked = double.NegativeInfinity;
    private FontSet? _fonts;
    private OverlayContext? _example;
    private double _exampleUntil;
    private long _lastStep, _coverVersion = 1;
    private bool _covered = true;
    private int _open, _coversOpen;

    /// <param name="overlays">Makes a set of overlays. Every audience gets its own.</param>
    /// <param name="driver">What the driver's overlays see.</param>
    /// <param name="post">Runs something on the race thread soon.</param>
    /// <param name="clock">Our steady clock, the one of the frames.</param>
    /// <param name="gameRuns">The program of a game runs, whether it gives data or not. Asked on the race thread.</param>
    /// <param name="past">What the driver's overlays show of a replay, null when they show none.</param>
    public WebPages(Func<IReadOnlyList<Overlay>> overlays, OverlayContext driver, Action<Action> post, Func<double> clock, Func<bool> gameRuns, Func<OverlayContext?>? past = null)
    {
        (_driver, _post, _clock, _gameRuns, _past, _step) = (driver, post, clock, gameRuns, past, Step);
        _viewers = new WebOutput(overlays(), viewers: true, _overlayPage.Version);
        _phone = new WebOutput(overlays(), viewers: false, _overlayPage.Version);
    }

    /// <summary>Pages open right now.</summary>
    public int Open => Volatile.Read(ref _open) + (DoorSays.Count > 0 ? 1 : 0);

    /// <summary>What the sign on the door says at the moment. Empty = no phone shows it.</summary>
    public IReadOnlyList<string> DoorSays => _clock() - Volatile.Read(ref _doorAsked) < SignIsGone ? _doorSays : [];

    /// <summary>What viewers see at the moment: true = the cover, false = the game, null = no page with the cover is open. For the settings page.</summary>
    public bool? CoverNow => Volatile.Read(ref _coversOpen) == 0 ? null : Volatile.Read(ref _covered);

    /// <summary>1 = normal, higher = drawn that many times less often. Set on the race thread.</summary>
    public int Slower { get; set; } = 1;

    /// <summary>New settings, any thread. The objects must not change any more.</summary>
    /// <param name="driverLook">Colours and units of the driver: the pit wall is his own screen. Viewers have a look of their own.</param>
    public void Apply(StreamSettings settings, LookSettings driverLook)
    {
        _settings = settings;
        _post(() =>
        {
            _viewers.Apply(settings.Page, settings.Page.Look, settings.MayBeSeen);
            _phone.Apply(settings.Phone, driverLook, _ => true);
            _coverVersion++;
            StepNow();
        });
    }

    /// <summary>Shows the garage cover for ten seconds, to arrange it in OBS without a game.</summary>
    public void TestCover() => _post(() =>
    {
        _guard.CoverFor(TestSeconds, _clock());
        StepNow();
    });

    /// <summary>Fills the pages with overlays with an invented race for ten minutes or until a game runs. The sign on the door only tells the truth.</summary>
    public void ShowExample() => Task.Run(() =>
    {
        var example = SampleRace.Make();
        _post(() =>
        {
            (_example, _exampleUntil) = (example, _clock() + ExampleSeconds);
            StepNow();
        });
    });

    /// <summary>The overlays for viewers with the size of their pictures, as they are in a full race. Any thread.</summary>
    public async Task<IReadOnlyList<ViewerPicture>> MeasureAsync()
    {
        var example = await Task.Run(static () => SampleRace.Make()).ConfigureAwait(false);
        var sizes = new TaskCompletionSource<IReadOnlyList<ViewerPicture>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(() =>
        {
            try
            {
                sizes.SetResult(_viewers.Measure(example, _fonts ??= new FontSet([new BuiltInFonts()], BuiltInFonts.Family)));
            }
            catch (Exception error)
            {
                sizes.SetException(error);
            }
        });
        return await sizes.Task.ConfigureAwait(false);
    }

    // ---- answers: pool threads ----

    /// <summary>A request from this PC. Another web site in the same browser reaches us too, but under its own name or with its own origin.</summary>
    public LocalAnswer AnswerHere(LocalRequest request)
    {
        var host = request.Headers.GetValueOrDefault("Host") ?? "";
        if (NameOf(host) is not ("127.0.0.1" or "localhost")) return LocalAnswer.NotFound;
        return Parts(request) switch
        {
            ["garage-cover"] => _garagePage.For(host),
            ["garage-cover", Live] => Connect(request, host, null),
            ["garage-cover", "state"] when _settings.GarageCover => OldPage,
            ["overlay", var id] when _viewers.HasAddress(id) => _overlayPage.For(host),
            ["overlay", var id, Live] when _viewers.HasAddress(id) => Connect(request, host, _viewers, id),
            ["worker.js"] => Worker,
            _ => LocalAnswer.NotFound,
        };
    }

    /// <summary>A request from the home network. There are only the pit wall and the sign on the door, each for those who have its own code.</summary>
    /// <param name="address">Our own address in that network.</param>
    /// <param name="wallCode">Empty = the pit wall is off. The same for the sign on the door.</param>
    public LocalAnswer AnswerHome(LocalRequest request, string address, string wallCode, string doorCode)
    {
        var host = request.Headers.GetValueOrDefault("Host") ?? "";
        if (NameOf(host) != address || Parts(request) is not [("wall" or "door") and var page, var given, .. var rest]) return LocalAnswer.NotFound;
        var code = page == "wall" ? wallCode : doorCode;
        if (code.Length == 0 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(code))) return Closed;
        return (page, rest) switch
        {
            ("wall", []) => _overlayPage.For(host),
            ("wall", [Live]) => Connect(request, host, _phone),
            ("door", []) => _doorPage.For(host),
            ("door", ["now"]) => new LocalAnswer(200, "application/json; charset=utf-8", default) { Live = TellDoorAsync },
            _ => LocalAnswer.NotFound,
        };
    }

    /// <summary>{"page", "words"}. Nothing at all when the race thread is stuck: the page then says that it knows nothing.</summary>
    private async Task TellDoorAsync(Stream stream, CancellationToken stop)
    {
        var saying = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(() => saying.SetResult(_door.Say(DoorFacts.Of(_driver.Race), DateTime.Now, _clock())));
        try
        {
            var words = await saying.Task.WaitAsync(TimeSpan.FromSeconds(5), stop).ConfigureAwait(false);
            // Only our own words, so nothing in them has to be escaped.
            await stream.WriteAsync(Encoding.UTF8.GetBytes($$"""{"page":"{{_doorPage.Version}}","words":["{{string.Join("\",\"", words)}}"]}"""), stop).ConfigureAwait(false);
            _doorSays = words;
            Volatile.Write(ref _doorAsked, _clock());
        }
        catch (TimeoutException)
        {
        }
    }

    private static string NameOf(string host) => host.Split(':')[0];

    private static string[] Parts(LocalRequest request) => request.Path.Trim('/').ToLowerInvariant().Split('/');

    /// <summary>The page itself opens the live connection. Browsers always say from which site a WebSocket comes, and no site can fake that.</summary>
    /// <param name="output">Null = the garage cover.</param>
    private LocalAnswer Connect(LocalRequest request, string host, WebOutput? output, string only = "")
    {
        if (request.Headers.GetValueOrDefault("Sec-WebSocket-Key") is not { } key) return NotAPage;
        if (request.Headers.GetValueOrDefault("Origin") != "http://" + host) return Refused;
#pragma warning disable CA5350 // The handshake of WebSockets asks for exactly this. It protects nothing.
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
#pragma warning restore CA5350
        return new LocalAnswer(101, "", default)
        {
            Headers = [new("Upgrade", "websocket"), new("Sec-WebSocket-Accept", accept)],
            Live = (stream, stop) => ServeAsync(output, output?.NewReader(only) ?? new WebReader("", 1), stream, stop),
        };
    }

    private async Task ServeAsync(WebOutput? output, WebReader reader, Stream stream, CancellationToken stop)
    {
        Interlocked.Increment(ref _open);
        _post(() =>
        {
            if (output is null) _garage.Add(reader);
            else output.Enter(reader);
            Volatile.Write(ref _coversOpen, _garage.Count);
            StepNow();
        });
        try
        {
            // A second without a letter: no game is running, or the race thread is stuck. Only if it answers, the page hears from us.
            while (true)
                if (!await reader.SendAsync(stream, stop).ConfigureAwait(false)) _post(_step);
        }
        catch (TimeoutException)
        {
        }
        catch (OperationCanceledException) when (output is null && !_settings.GarageCover)
        {
            // Without this the page would think that we have crashed, and cover for ever.
            await WebReader.SayAsync(stream, """{"off":true}"""u8.ToArray()).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _open);
            _post(() =>
            {
                if (output is null) _garage.Remove(reader);
                else output.Leave(reader);
                Volatile.Write(ref _coversOpen, _garage.Count);
                reader.Dispose();
            });
        }
    }

    // ---- drawing: race thread ----

    /// <summary>After every frame. Costs nothing while no page is open.</summary>
    public void Step()
    {
        if (Volatile.Read(ref _open) == 0 && _example is null) return;
        var clock = _clock();
        StepGarage(clock);
        var step = (long)(clock * Overlay.StepsPerSecond);
        if (step == _lastStep) return;
        _lastStep = step;
        if (clock > _exampleUntil || _driver.Race.Live) _example = null;
        if (_viewers.Readers + _phone.Readers == 0) return;
        _fonts ??= new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        // Viewers see the running race also while he winds back. A replay from a file has none beside it: whoever makes a film of it wants the overlays in there.
        var shown = _example ?? (_driver.Race.Me < 0 ? _past?.Invoke() : null) ?? _driver;
        shown.Go(clock);
        _viewers.Step(shown, step, clock, Slower, _fonts);
        _phone.Step(shown, step, clock, Slower, _fonts);
    }

    private void StepNow()
    {
        _lastStep = 0;
        Step();
    }

    /// <summary>
    /// {"page", "cover", "text", "ground", "ink"} when it changes and every second; {"off"} while the cover is switched off.
    /// Looks at every frame: each picture in which the garage is open is one too many.
    /// </summary>
    private void StepGarage(double clock)
    {
        if (_garage.Count == 0) return;
        var covers = _guard.Covers(_driver.Race, _gameRuns(), clock);
        if (covers != _covered) (_covered, _coverVersion) = (covers, _coverVersion + 1);
        var settings = _settings;
        foreach (var reader in _garage)
        {
            if (!reader.Free || (reader.Seen[0] == _coverVersion && clock - reader.LastLetter < WebReader.SignOfLife)) continue;
            var json = reader.Begin();
            json.WriteString("page", _garagePage.Version);
            if (settings.GarageCover)
            {
                json.WriteBoolean("cover", covers);
                json.WriteString("text", settings.GarageText);
                json.WriteString("ground", Opaque(settings.GarageColor));
                json.WriteString("ink", Opaque(settings.GarageTextColor));
            }
            else json.WriteBoolean("off", true);
            reader.Seen[0] = _coverVersion;
            reader.Post(clock);
        }
    }

    /// <summary>A browser also knows colours that let the garage shine through. Empty = the page takes its own.</summary>
    private static string Opaque(string? color) => color is not null && Rgba.TryParse(color, out _) ? color : "";
}
