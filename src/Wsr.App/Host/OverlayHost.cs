using System.Diagnostics;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Demo;
using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// Shows the overlays. Everything runs on the race thread. One clock of 30 steps per second drives all of them; each one
/// paints on a divisor of it, only what changed, in one batch. Those that go with the game (<see cref="Overlay.WithTheGame"/>) paint between two steps too. Windows are created once per session and stay.
/// </summary>
internal sealed class OverlayHost : IDisposable
{
    private const int ErrorsBeforeOff = 20;
    private const double OutOfTheCar = 2, LookEvery = 2;
    /// <summary>A millisecond for all overlays of one step. What finds no room comes with the next one.</summary>
    private static readonly long Budget = Stopwatch.Frequency / 1000;
    /// <summary>What is painted every second step or with every one has to run smoothly and never waits for room.</summary>
    private const int Smooth = 2;
    /// <summary>Seconds between two pictures of an overlay that goes with the game. The game has a new one every 0.0167 seconds, a little sooner or later: each of them counts, and two that come at once do not.</summary>
    private const double Shortest = 0.01;
    /// <summary>The same while nothing moves in it.</summary>
    private const double WhileStill = 0.25;
    /// <summary>Seconds between two pictures of an overlay that he pulls larger, and more sizes of letters than all overlays together need.</summary>
    private const double PullEvery = 0.012;
    private const int ManyFonts = 120;
    private readonly List<Item> _items = [];
    private readonly FontSet _fonts;
    private readonly GdiFontSource _systemFonts = new();
    private readonly DirtyRegion _dirty = new();
    private readonly Dictionary<string, bool> _byButton = [];
    private readonly List<Box> _taken = [];
    private AppSettings _settings = new();
    private List<Screen> _screens = [];
    private long _lastStep;
    private double _clock;
    private (RaceState? Race, long Info, SessionKind Session, Sim Game) _laidOut;
    /// <summary>The windows were laid out for driving, and the driver's car and the session were known.</summary>
    private bool _fits;
    /// <summary>What everything about the race looks at: the running session, or while the game shows a replay the moment in the picture.</summary>
    private OverlayContext _shown = null!;
    /// <summary>Since when, on the clock of the running session.</summary>
    private double _since;
    private bool _late;
    /// <summary>He arranges the overlays for a game that does not run: an invented race of it, as large as on the track, because rows and columns are others in every game. Null until it has been driven.</summary>
    private OverlayContext? _sample;
    private Sim _sampleOf;
    /// <summary>It comes from another thread.</summary>
    private volatile OverlayContext? _newSample;
    private int _first;
    private double _nextCost, _nextLook, _drove = double.NegativeInfinity;
    private bool _editing;
    private string _arranged = "";
    private Pull? _pull;
    private double _nextPull;

    public OverlayHost(IEnumerable<Overlay> overlays)
    {
        _fonts = new FontSet([new BuiltInFonts(), _systemFonts], BuiltInFonts.Family);
        foreach (var overlay in overlays) _items.Add(new Item(overlay));
    }

    /// <summary>The monitors of this PC. A test puts others there, because a machine without people has only one.</summary>
    internal Func<List<Screen>> Monitors { get; init; } = Screens.All;

    /// <summary>Raised on the race thread after the driver moved an overlay or made it larger: id, its new place, the screen it is on, and its size.</summary>
    public event Action<string, Box, Screen, OverlaySize>? Moved;

    /// <summary>Raised on the race thread when a click on an overlay means something, or another program asks one to close.</summary>
    public event Action<AppCommand>? Clicked;

    public OverlayContext Context { get; private set; } = null!;

    /// <summary>Longest time in milliseconds the race thread may sleep.</summary>
    public uint WaitAtMost => _items.Exists(item => item.Window is { Visible: true }) ? 33u : uint.MaxValue;

    /// <summary>Of the last second. A new list every second, for any thread.</summary>
    public IReadOnlyList<OverlayCost> Costs { get; private set; } = [];

    /// <summary>1 = normal, higher = every overlay paints that many times less often (processor limit reached).</summary>
    public int Slower { get; set; } = 1;

    public void Attach(RaceState race) => Context = _shown = new OverlayContext(race);

    /// <summary>The race that belongs to the picture of the game, see <see cref="RaceState.OnScreen"/>.</summary>
    /// <param name="late">It is still on its way to the moment in the picture: what stands there is dimmed so long.</param>
    /// <param name="watched">The car the camera follows.</param>
    public void Follow(RaceState race, bool late, int watched)
    {
        _late = late;
        if (!ReferenceEquals(race, _shown.Race)) (_shown, _since) = (race.IsPast ? new OverlayContext(race) { Example = _editing } : Context, Context.Race.Now);
        if (!race.IsPast) return;
        // What the engineer said before is no answer to a question about the replay.
        if (Context.Card.Clock >= _since) (_shown.Card, _shown.Tap) = (Context.Card, Context.Tap);
        if (_shown.Pointed.Car != watched) _shown.Pointed = watched < 0 ? PointedCar.None : new PointedCar(watched, double.PositiveInfinity);
    }

    /// <summary>What is shown of a replay, null when the game shows none or nobody knows anything about it.</summary>
    public OverlayContext? Past => _shown.Race.IsPast ? _shown : null;

    /// <summary>What a chat says is new now, whatever the picture shows.</summary>
    private OverlayContext ContextOf(Overlay overlay) => overlay.Spec.WorksWithoutGame ? Context : _shown;

    /// <summary>What is measured and drawn: that, or the invented race.</summary>
    private OverlayContext Drawn(Overlay overlay) =>
        ContextOf(overlay) is var now && _editing && (now.Race.Me < 0 || now.Race.Info.Sim != Game) && _sample is { } sample && sample.Race.Info.Sim == Arranged ? sample : now;

    /// <summary>The game he arranges them for. When none has ever run it looks like iRacing.</summary>
    private Sim Arranged => Game != Sim.None ? Game : _settings.FirstGame != Sim.None ? _settings.FirstGame : Sim.IRacing;

    /// <summary>All overlays off for the moment, by button or tray.</summary>
    public bool Hidden { get; set; }

    /// <summary>The layout in use, null = the normal one.</summary>
    public LayoutSettings? Layout { get; private set; }
    /// <summary>The game whose places are used: the one that runs or ran last, or the one the driver arranges.</summary>
    public Sim Game { get; private set; }

    /// <summary>Shows or hides one overlay until the session or the layout changes.</summary>
    public void Toggle(string id) => _byButton[id] = !IsOn(_items.Find(item => item.Overlay.Spec.Id == id));

    /// <summary>By the settings or by a button, whether it is on the screen now or not.</summary>
    public bool AnyOn
    {
        get
        {
            foreach (var item in _items)
                if (IsOn(item)) return true;
            return false;
        }
    }

    private bool IsOn(Item? item) => item is not null && _byButton.GetValueOrDefault(item.Overlay.Spec.Id, item.Settings.On);

    public bool Editing => _editing;

    /// <summary>Lets the driver move the overlays, or ends it.</summary>
    /// <param name="what">See <see cref="CommandKind.EditLayout"/>.</param>
    public void Edit(bool on, string what)
    {
        // A button at the wheel can end it while he still holds one of them: he keeps what he sees.
        foreach (var item in _items) item.Window?.LetGo();
        (_editing, _arranged, Context.Example, _shown.Example, _pull) = (on, on ? what : "", on, on, null);
        Apply(_settings);
        if (on && _sampleOf != Arranged)
        {
            var game = _sampleOf = Arranged;
            Task.Run(() => _newSample = SampleRace.Make(DemoScript.Busy with { Sim = game }));
        }
        foreach (var item in _items)
        {
            item.Window?.SetMovable(on);
            if (!on) item.CloseSign();
        }
    }

    /// <summary>The texts that are on the screen now, for a problem report. Overlays that are only for the driver (chat, engineer) stay out of it, and so do those that may speak of a lap which he has bought.</summary>
    /// <param name="everything">For files that stay with him: only the chat stays out then, because others have written it.</param>
    public List<ShownText> Shown(bool everything = false)
    {
        // var hasBought = Context.Race.Target.Lap is { Bought: true };  // 261226-134130 CLA
        var target = Context.Race.Target;  // 261226-134130 CLA
        var hasBought = target.Lap is { Bought: true } || target.ByName.File is { Bought: true };
        // return [.. _items.Where(item => item.Window is { Visible: true } && (everything ? item.Overlay is not ChatOverlay : item.Overlay.Spec.Audience != Audience.DriverOnly && !(hasBought && item.Overlay is DeltaOverlay or InputsOverlay)))  // 261226-160929 CLA
        return [.. _items.Where(item => item.Window is { Visible: true } && (everything ? item.Overlay is not ChatOverlay : item.Overlay.Spec.Audience != Audience.DriverOnly && !(hasBought && item.Overlay is DeltaOverlay or InputsOverlay or DashboardOverlay)))  // 261226-160929 CLA
            .SelectMany(item => ShownText.In(item.Overlay.Spec.Id, item.Picture))];
    }

    public void Apply(AppSettings settings)
    {
        var areNew = !ReferenceEquals(settings, _settings);
        _settings = settings;
        _screens = Monitors();
        // While he makes something larger every step has letters of its own. All pictures are painted anew without them.
        var isFull = _fonts.Count > ManyFonts;
        if (isFull) _fonts.Clear();
        foreach (var item in _items)
        {
            if (isFull) item.Backdrop.Dispose();
            item.Fresh |= isFull;
            // What he had in his hand has arrived here.
            if (areNew && item.Window is not { Held: true }) item.InHand = null;
        }
        LayOut();
    }

    private void LayOut()
    {
        var settings = _settings;
        Context.Race.Settings = settings.Race;
        var race = _shown.Race;
        var (chosen, name) = AppCommand.PlacesIn(_arranged);
        // Another game has started since he began to move them: from now on he moves what he sees.
        if (chosen != Sim.None && _laidOut.Game != race.Info.Sim) (chosen, _arranged) = (Sim.None, AppCommand.PlacesOf(Sim.None, name));
        (_laidOut, _fits) = ((race, race.Info.Version, race.Session.Kind, race.Info.Sim), !_shown.Garage && race.Me >= 0 && race.Session.Kind != SessionKind.Unknown);
        var layout = _arranged.Length > 0 ? settings.Layouts.Find(known => known.Name == name)
            : settings.LayoutFor(race.Info.Sim, race.Session.Kind, race.Info.PlayerCar.Path, race.Me >= 0 ? race.Info.Driver(race.Me)?.ClassName ?? "" : "");
        if (layout?.Name != Layout?.Name) _byButton.Clear();
        Layout = layout;
        Game = layout is { When.Game: not Sim.None and var only } ? only : chosen != Sim.None ? chosen : race.Info.Sim;
        var game = Screens.Primary(_screens);
        foreach (var item in _items)
        {
            var before = item.Settings.On;
            item.Settings = item.InHand ?? settings.Overlay(item.Overlay.Spec, layout, Game);
            // The last word counts. What a button has switched on would stay although he switches it off in the settings.
            if (item.Settings.On != before) _byButton.Remove(item.Overlay.Spec.Id);
            var screen = Placement.Home(item.Settings, _screens, game);
            item.ValuePixels = screen.ValuePixels(settings.Look);
            var (width, height) = Dress(item, screen.Area);
            var place = Placement.Resolve(item.Settings, screen.Area, width, height);
            // What the driver holds in his hand stays there, however large it gets meanwhile.
            item.Place = item.Window is { Held: true, Place: var held } ? place with { X = held.X, Y = held.Y } : place;
            item.Errors = 0;
            item.Rebuild(settings.Look);
            item.Window?.KeepToHimself(settings.Stream.OnlyMine);
        }
        // More rows, or another game: what he pulls finds room for them in what he gives it.
        if (_pull is not null) _pull.IsNews = true;
    }

    /// <summary>For an overlay that shows others in itself.</summary>
    private OverlaySettings Others(OverlaySpec spec) => _settings.Overlay(spec, Layout, Game);

    /// <summary>The style for its settings. Returns how large the window is with it: Windows gives nobody one of any size, and a file with settings can be written by hand.</summary>
    private (int Width, int Height) Dress(Item item, Box screen)
    {
        var context = Drawn(item.Overlay);
        // item.Style = new OverlayStyle(item.Overlay.Spec, item.Settings, _settings.Look, context.Race.Info, _fonts, item.ValuePixels);  // 261226-160929 CLA
        item.Style = new OverlayStyle(item.Overlay.Spec, item.Settings, _settings.Look, context.Race.Info, _fonts, item.ValuePixels, Others);  // 261226-160929 CLA
        var (width, height) = item.Size = item.Overlay.Measure(context, item.Style);
        return (Math.Clamp(width, 8, screen.Width), Math.Clamp(height, 4, screen.Height));
    }

    /// <summary>
    /// The game, the session, the car, the classes and whether the driver sits in it decide which layout is used and how large
    /// overlays are. A window that changes its size costs the game a frame, so this waits until the car stands or nobody drives.
    /// Who starts the app in the middle of a race gets the right sizes at once: until then they are those of no game at all, or
    /// those of the garage, because iRacing's first picture in the car does not say yet that he drives.
    /// </summary>
    private void FollowSession(double clock)
    {
        var (race, player) = (_shown.Race, Context.Race.Frame.Player);
        // One picture without the driver may be a hiccup, and a car that still rolls is still raced.
        if (player.Driving || player.Speed >= 1) _drove = clock;
        // On the way to a moment of the replay the facts change all the time, and nobody sees it.
        if (_late) return;
        // What was then is shown as it looked then.
        var garage = !race.IsPast && clock - _drove > OutOfTheCar;
        var fits = _fits && _laidOut.Game == race.Info.Sim;
        if ((_laidOut == (race, race.Info.Version, race.Session.Kind, race.Info.Sim) && garage == _shown.Garage && !(garage && HasGrown(clock))) || (!race.IsPast && fits && player.Driving && !(player.Speed < 1))) return;
        if (_laidOut.Race == race && _laidOut.Session != race.Session.Kind) _byButton.Clear();
        _shown.Garage = garage;
        LayOut();
    }

    /// <summary>A car shows its energy for the first time when it is on track, and Fuel gets a second line. Who sits in the car keeps his sizes, so that is looked for in the garage.</summary>
    private bool HasGrown(double clock)
    {
        if (clock < _nextLook) return false;
        _nextLook = clock + LookEvery;
        foreach (var item in _items)
            if (item.Overlay.Measure(Drawn(item.Overlay), item.Style) != item.Size) return true;
        return false;
    }

    /// <summary>For one step. Out of the car nobody notices a longer one, and everything has its new size at once.</summary>
    private long Room => Context.Race.Frame.Player.Driving ? Budget : 8 * Budget;

    public void Step(double clock)
    {
        if (_pull is { IsNews: true } && clock >= _nextPull)
        {
            _nextPull = clock + PullEvery;
            FollowHand(_pull);
        }
        _clock = clock;
        var step = (long)(clock * Overlay.StepsPerSecond);
        // if (step == _lastStep) return;  // 261226-134130 CLA
        if (step == _lastStep)  // 261226-134130 CLA
        {
            GoWithTheGame();
            return;
        }
        _lastStep = step;
        if (_newSample is { } driven)
        {
            _newSample = null;
            // He may have gone on to the next game before it was ready.
            if (driven.Race.Info.Sim == _sampleOf) _sample = driven;
            LayOut();
        }
        FollowSession(clock);
        _shown.Go(clock);
        var (started, isFirst, begin) = (Stopwatch.GetTimestamp(), true, _first);
        for (var i = 0; i < _items.Count; i++)
        {
            var place = (begin + i) % _items.Count;
            var item = _items[place];
            var context = ContextOf(item.Overlay);
            if (_late && context.Race.IsPast)
            {
                item.Dim();
                continue;
            }
            var visible = ShouldShow(item, context);
            if (!visible)
            {
                item.Window?.Show(false);
                continue;
            }
            // var rate = item.Settings.Rate > 0 ? Math.Min(item.Settings.Rate, item.Overlay.Spec.Rate) : item.Overlay.Spec.Rate;  // 261226-134130 CLA
            // removed  261226-134130 CLA
            if (IsJustPainted(item)) continue;
            // var every = Math.Max(1, Overlay.StepsPerSecond / Math.Max(1, rate)) * Slower;  // 261226-134130 CLA
            var every = Math.Max(1, Overlay.StepsPerSecond / Math.Max(1, item.Rate)) * Slower;  // 261226-134130 CLA
            var due = step - item.LastPaint >= every && (step % every == 0 || step - item.LastPaint > every);
            if (!due && !item.IsDim && item.Window is { Visible: true }) continue;
            if (item.Overlay.Spec.HoldsWhenBusy && _settings.Look.CalmWhenBusy && context.Race is { IsPast: false, Track.Busy: true } && !_editing && step - item.LastPaint < Overlay.StepsPerSecond * 4) continue;
            if (!isFirst && (every > Smooth || item.Window is null) && Stopwatch.GetTimestamp() - started + item.Took > Room)
            {
                // The first one that has to wait begins the next step.
                if (_first == begin) _first = place;
                continue;
            }
            Paint(item, context, step);
            isFirst = false;
        }
        if (_editing) ShowSigns();
        if (clock >= _nextCost) CountCosts(clock);
    }

    /// <summary>Between two steps: the few that move with every picture of the game.</summary>
    private void GoWithTheGame()
    {
        if (Slower > 1 || _late) return;
        foreach (var item in _items)
        {
            if (item.Rate < Overlay.WithTheGame || item.Window is not { Visible: true } || item.Fresh || item.Errors >= ErrorsBeforeOff || IsJustPainted(item)) continue;
            _shown.Go(_clock);
            Paint(item, ContextOf(item.Overlay), item.LastPaint);
        }
    }

    private bool IsJustPainted(Item item) => item.Rate >= Overlay.WithTheGame && !item.Fresh && _clock - item.PaintedAt is var passed && (passed < Shortest || (passed < WhileStill && !item.Overlay.Moves(ContextOf(item.Overlay), item.Style)));

    private bool ShouldShow(Item item, OverlayContext context)
    {
        if (!IsOn(item) || item.Errors >= ErrorsBeforeOff) return false;
        if (_editing) return true;
        var race = context.Race;
        var player = race.Frame.Player;
        if (Hidden || !item.Overlay.HasData(context) || (_settings.Look.HideInPitBox && player.InPitStall)) return false;
        // It has nothing to do with his car, so any session and any replay will do. But it goes with the game: nobody wants it on his desktop for the rest of the evening.
        if (item.Overlay.Spec.WorksWithoutGame && item.Settings.ShowInGarage) return race.Live || _shown.Race.Live;
        if (!race.Live || race.Me < 0) return false;
        // Every replay is like the garage, also one from a file: he wants to see the picture.
        // return (player.Driving && !player.InReplay) || (race.IsPast && player.InReplay) || item.Settings.ShowInGarage;  // 261226-153942 CLA
        return race.IsAtTheWheel || item.Settings.ShowInGarage;  // 261226-153942 CLA
    }

    private void Paint(Item item, OverlayContext context, long step)
    {
        var started = Stopwatch.GetTimestamp();
        // item.LastPaint = step;  // 261226-134130 CLA
        (item.LastPaint, item.PaintedAt) = (step, _clock);  // 261226-134130 CLA
        try
        {
            // Asked here and not in there: what the window has to know about the mouse would be a new object for every picture.
            if (item.Window is null) item.OpenWindow(this, _settings.Look);
            var window = item.Window!;
            var (now, before) = item.NextLists();
            now.Begin(item.Place.Width, item.Place.Height, item.Style.Background);
            item.Overlay.Compose(Drawn(item.Overlay), item.Style, now);
            _dirty.Clear();
            if (item.Fresh) _dirty.Add(new Box(0, 0, now.Width, now.Height));
            else _dirty.Compare(before, now);
            if (!_dirty.IsEmpty)
            {
                if (!item.Fresh && now.StandsOnSame(before)) Painter.PaintMoving(window.Surface, before, now, _fonts, item.Backdrop);
                else Painter.Paint(window.Surface, now, _fonts, _dirty.Boxes, item.Backdrop);
                window.Present(_dirty.Joined(OverlayWindow.PieceCosts));
                item.Pixels += (int)_dirty.Area;
                item.Paints++;
            }
            item.Fresh = item.IsDim = false;
            window.Show(true);
        }
        catch (Exception error)
        {
            // The lists no longer tell what is on the screen: start with a whole picture next time.
            item.Fresh = true;
            item.Errors++;
            Log.Error($"overlay {item.Overlay.Spec.Id}", error);
            if (item.Errors < ErrorsBeforeOff) return;
            Log.Warn($"overlay {item.Overlay.Spec.Id} was switched off after repeated errors");
            item.Window?.Show(false);
        }
        item.Took = Stopwatch.GetTimestamp() - started;
        item.Ticks += item.Took;
    }

    /// <summary>Frames and names while he moves them. One of them may be in his hand, so they follow with every step.</summary>
    private void ShowSigns()
    {
        _taken.Clear();
        foreach (var item in _items)
            if (item.Window is { Visible: true } window) _taken.Add(window.Place);
        foreach (var item in _items)
        {
            if (item.Window is not { Visible: true, Place: var place })
            {
                item.CloseSign();
                continue;
            }
            // Like the titles of windows: all in one size, however large the overlay is.
            var sign = MoveSign.Around(place, item.Overlay.Spec.Title, [item.Style.Sized(item.ValuePixels, 600), item.Style.Sized(item.ValuePixels * 0.76f)], ScreenUnder(place).Area, _taken);
            if (!sign.Name.IsEmpty) _taken.Add(sign.Name);
            item.ShowSign(sign, _fonts);
        }
    }

    private void CountCosts(double clock)
    {
        _nextCost = clock + 1;
        Costs = [.. _items.Where(item => item.Paints > 0 || item.Ticks > 0).Select(item => new OverlayCost(item.Overlay.Spec.Id, item.Ticks * 1e6 / Stopwatch.Frequency, item.Paints, item.Pixels))];
        foreach (var item in _items) (item.Ticks, item.Paints, item.Pixels) = (0, 0, 0);
    }

    private Box SnapWhileDragging(Item item, Box place) => IsAltDown ? place : Placement.Snap(place, ScreenUnder(place).Area, PlacesBeside(item));

    /// <summary>He pulls edges of an overlay, and the mouse is so far from where he has taken them. The overlay follows with the next step: a mouse can say a thousand times per second where it is.</summary>
    private void PullTo(Item item, Edges held, int dx, int dy)
    {
        // if (_pull?.Item != item) _pull = new Pull(item, held, item.Place, new Sizing(item.Overlay, Drawn(item.Overlay), item.Settings, _settings.Look, _fonts, item.ValuePixels));  // 261226-160929 CLA
        if (_pull?.Item != item) _pull = new Pull(item, held, item.Place, new Sizing(item.Overlay, Drawn(item.Overlay), item.Settings, _settings.Look, _fonts, item.ValuePixels, Others));  // 261226-160929 CLA
        (_pull.X, _pull.Y, _pull.IsNews) = (dx, dy, true);
    }

    /// <summary>Everything in it is drawn for the new room at once: from the size it had when he took it, so that the way back leads to the same picture.</summary>
    private void FollowHand(Pull pull)
    {
        pull.IsNews = false;
        var (item, screen) = (pull.Item, ScreenUnder(pull.From).Area);
        var (width, height) = Placement.Pull(pull.From, pull.Held, pull.X, pull.Y, screen, IsAltDown ? [] : PlacesBeside(item));
        item.Settings = item.InHand = pull.Sizing.To(width, height, pull.Held, out _);
        (width, height) = Dress(item, screen);
        TakeTo(item, Placement.Resized(pull.From, pull.Held, width, height, screen));
    }

    /// <summary>Its new room and the picture for it, at the same moment.</summary>
    private void TakeTo(Item item, Box place)
    {
        item.Place = place;
        item.Fresh |= item.Window?.Move(place) ?? true;
        Paint(item, ContextOf(item.Overlay), item.LastPaint);
    }

    /// <summary>A double click: the size it starts with, where it hangs on the screen.</summary>
    private void StartAgain(Item item)
    {
        var (settings, screen) = (item.Settings.Copy(), ScreenUnder(item.Place).Area);
        settings.StartAgain(item.Overlay.Spec);
        item.Settings = settings;
        var (width, height) = Dress(item, screen);
        TakeTo(item, Placement.Resolve(settings, screen, width, height));
        Keep(item);
    }

    private void Drop(Item item)
    {
        if (_pull is { } pull)
        {
            if (pull.IsNews) FollowHand(pull);
            _pull = null;
        }
        else item.Place = item.Window!.Place;
        Keep(item);
    }

    /// <summary>Until his settings come back with it, it stays as he has left it.</summary>
    private void Keep(Item item)
    {
        var (settings, screen) = (item.Settings.Copy(), ScreenUnder(item.Place));
        // Placement.Store(settings, item.Place, screen.Area, screen.Id);  // 261231-193552 CLA
        Placement.Store(settings, item.Place, screen.Area, screen.Id, item.Overlay.Spec.GrowsDown);  // 261231-193552 CLA
        item.Settings = item.InHand = settings;
        Moved?.Invoke(item.Overlay.Spec.Id, item.Place, screen, settings);
    }

    private static bool IsAltDown => (User32.GetAsyncKeyState(0x12) & 0x8000) != 0;

    private Box[] PlacesBeside(Item one) => [.. _items.Where(item => item != one && item.Window is { Visible: true }).Select(item => item.Place)];

    private Screen ScreenUnder(Box place) =>
        _screens.Find(screen => screen.Area.Contains(place.X + (place.Width / 2), place.Y + (place.Height / 2))) ?? Screens.Primary(_screens);

    public void Dispose()
    {
        foreach (var item in _items) item.Dispose();
        _systemFonts.Dispose();
    }

    /// <param name="From">Where it was when he took it.</param>
    private sealed record Pull(Item Item, Edges Held, Box From, Sizing Sizing)
    {
        public int X { get; set; }
        public int Y { get; set; }
        public bool IsNews { get; set; }
    }

    private sealed class Item(Overlay overlay) : IDisposable
    {
        /// <summary>Windows 11 can take the transparency from the picture itself since 24H2.</summary>
        private static readonly Glass SeeThrough = Environment.OSVersion.Version.Build >= 26100 ? Glass.Bitmap : Glass.Layered;
        private DisplayList _now = new(), _before = new();
        private (Glass Glass, bool ClickThrough, bool Passive) _kind;
        private OverlayWindow? _signWindow;
        private MoveSign _sign;

        public Overlay Overlay { get; } = overlay;
        public OverlaySettings Settings = new();
        /// <summary>As he has just moved or pulled it, until the settings know.</summary>
        public OverlaySettings? InHand;
        public OverlayStyle Style = null!;
        /// <summary>See <see cref="Screen.ValuePixels"/>.</summary>
        public float ValuePixels;
        public OverlayWindow? Window;
        /// <summary>What it has asked for, and what it has got on this screen.</summary>
        public (int Width, int Height) Size;
        public Box Place;
        public long LastPaint;
        /// <summary>The same by the clock.</summary>
        public double PaintedAt;
        /// <summary>The next picture is painted as a whole. / What stands there is not from the moment that the game shows.</summary>
        public bool Fresh = true, IsDim;
        public int Errors, Paints, Pixels;
        /// <summary>What it cost since the costs were counted, and the last time.</summary>
        public long Ticks, Took;

        /// <summary>Pictures per second, at most.</summary>
        public int Rate => Settings.Rate > 0 ? Math.Min(Settings.Rate, Overlay.Spec.Rate) : Overlay.Spec.Rate;

        /// <summary>What was painted last.</summary>
        public DisplayList Picture => _now;
        /// <summary>What stands still in it.</summary>
        public Backdrop Backdrop { get; } = new();

        public (DisplayList Now, DisplayList Before) NextLists()
        {
            (_now, _before) = (_before, _now);
            return (_now, _before);
        }

        public void Dim()
        {
            if (IsDim || Window is not { Visible: true } window) return;
            window.Surface.Dim();
            window.Present([window.Surface.Bounds]);
            IsDim = Fresh = true;
        }

        public void Rebuild(LookSettings look)
        {
            LastPaint = 0;
            if (Window is null) return;
            if (KindFor(look) != _kind)
            {
                Window.LetGo();
                Dispose();
            }
            else Fresh |= Window.Move(Place);
        }

        private (Glass, bool, bool) KindFor(LookSettings look) =>
            // (Style.SeeThrough ? SeeThrough : Glass.Solid, look.ClickThrough && !Overlay.WantsClicks(Style), look.PassiveWindows);  // 261226-134130 CLA
            (Style.Background.A < byte.MaxValue ? SeeThrough : Glass.Solid, look.ClickThrough && !Overlay.WantsClicks(Style), look.PassiveWindows);  // 261226-134130 CLA

        public void OpenWindow(OverlayHost host, LookSettings look)
        {
            _kind = KindFor(look);
            Window = new OverlayWindow($"wesimracers {Overlay.Spec.Title}", Place, _kind.Glass, _kind.ClickThrough, _kind.Passive)
            {
                Reach = Math.Max(8, host.ScreenUnder(Place).Area.Height / 150),
                Dragging = (_, place) => host.SnapWhileDragging(this, place),
                Pulling = (held, x, y) => host.PullTo(this, held, x, y),
                Dropped = _ => host.Drop(this),
                DoubleClicked = () => host.StartAgain(this),
                Clicked = (_, x, y) =>
                {
                    if (Overlay.Click(host.ContextOf(Overlay), Style, x, y) is { Kind: not CommandKind.None } command) host.Clicked?.Invoke(command);
                },
                AskedToEnd = () => host.Clicked?.Invoke(new AppCommand(CommandKind.Quit)),
            };
            Window.SetMovable(host.Editing);
            Window.KeepToHimself(host._settings.Stream.OnlyMine);
            Fresh = true;
        }

        public void ShowSign(in MoveSign sign, FontSet fonts)
        {
            var isNew = _signWindow is null;
            // Where nothing is painted the mouse goes through this kind of window, to the overlay or to the game.
            _signWindow ??= new OverlayWindow($"wesimracers {Overlay.Spec.Title} (name)", sign.Window, Glass.Layered, clickThrough: false, passive: false) { Frames = Window };
            Window!.Name = sign.Name;
            if (_signWindow.Move(sign.Window) || isNew || !sign.LooksLike(_sign))
            {
                var list = new DisplayList();
                sign.Compose(list, Overlay.Spec.Title, Style.Theme);
                Painter.Paint(_signWindow.Surface, list, fonts, [_signWindow.Surface.Bounds]);
                _signWindow.Present([_signWindow.Surface.Bounds]);
            }
            _sign = sign;
            _signWindow.Show(true);
        }

        public void CloseSign()
        {
            _signWindow?.Dispose();
            _signWindow = null;
        }

        public void Dispose()
        {
            CloseSign();
            Backdrop.Dispose();
            Window?.Dispose();
            Window = null;
        }
    }
}
