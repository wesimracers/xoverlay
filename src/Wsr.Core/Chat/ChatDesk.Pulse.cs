using Wsr.Core.Overlays;
using Wsr.Core.Pulse;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <param name="Signal">In dBm, see <see cref="IStrapRadio.SearchAsync"/>.</param>
public readonly record struct FoundStrap(Strap Strap, int Signal);

/// <summary>A search for straps that the driver watches.</summary>
/// <param name="Found">In the order in which they were found, so that nothing jumps away under his mouse.</param>
/// <param name="Trouble">Why nobody can search, empty = all is well.</param>
public sealed record StrapSearch(bool Running, IReadOnlyList<FoundStrap> Found, string Trouble);

/// <summary>His pulse: from the strap itself over the Bluetooth of this PC, or from a widget of Pulsoid when something else holds the strap.</summary>
public sealed partial class ChatDesk
{
    private const double SearchFor = 20;
    private Strap? _strap;
    private StrapSearch? _search;
    private CancellationTokenSource? _searching;
    private volatile int _beats;
    private bool _askedOldApp;

    /// <summary>The number on the screen now, 0 = none. Any thread.</summary>
    public int Beats => _beats;

    private void FollowPulse()
    {
        Follow(ChatPlatform.Heart, ShowsHeart(), $"{Changes(Strap.Secret)}/{Changes(Pulsoid.Widget)}", link =>
        {
            if (_strap is { } strap && _world.Straps is { } radio) Start(() => StrapLine.HoldAsync(radio, strap, link.Show, link.Tell, now => Post(() => Moved(now)), _world.Time, link.Stop.Token));
            else if (_world.Secrets.Read(Pulsoid.Widget) is { Length: > 0 } widget) Start(() => Pulsoid.WatchAsync(_world.Web, widget, link.Show, link.Tell, _world.Time, link.Stop.Token));
            // He can do nothing about it in the car, so it is no alarm on the way to the start: the page says it.
            else link.Tell(Health.Waiting, "Choose your strap first.");
        });
        if (ShowsHeart()) TakeOldWidget();
    }

    /// <summary>The heart rate is fetched exactly while some screen shows it: the driver's, a layout, the stream page or a phone.</summary>
    private bool ShowsHeart()
    {
        return Shows(_settings.Overlays) || InAGame(_settings.Places) || _settings.Layouts.Any(layout => Shows(layout.Overlays) || InAGame(layout.Places))
            || (_settings.Stream.Page.On && Shows(_settings.Stream.Page.Overlays)) || (_settings.Stream.Phone.On && Shows(_settings.Stream.Phone.Overlays));

        static bool Shows(Dictionary<string, OverlaySettings> overlays) => overlays.GetValueOrDefault(HeartOverlay.Id)?.On == true;
        static bool InAGame(Dictionary<Model.Sim, Dictionary<string, OverlayPlace>> places) => places.Values.Any(there => there.GetValueOrDefault(HeartOverlay.Id)?.On == true);
    }

    /// <summary>
    /// Whoever has brought his old settings along before this app could read a widget gets the address of his now, and so does
    /// whoever never did. Once: an address that he has thrown away stays away.
    /// </summary>
    private void TakeOldWidget()
    {
        if (_settings.Chat.OldWidgetSeen || _askedOldApp) return;
        _askedOldApp = true;
        if (!_kept.Contains(Pulsoid.Widget) && !_kept.Contains(Strap.Secret) && _world.OldWidget() is { Length: > 0 } widget) Keep(Pulsoid.Widget, widget);
        _world.SawOldWidget();
    }

    // ---- which strap ----

    public void SearchStraps() => Post(() =>
    {
        _searching?.Cancel();
        var stop = _searching = new CancellationTokenSource();
        (_search, _hurry) = (new StrapSearch(true, [], ""), true);
        Start(async () =>
        {
            var trouble = "";
            using var enough = new CancellationTokenSource(TimeSpan.FromSeconds(SearchFor), _world.Time);
            using var either = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, enough.Token, _over.Token);
            try
            {
                var state = _world.Straps is { } radio ? await radio.StateAsync(either.Token).ConfigureAwait(false) : BluetoothState.Missing;
                trouble = state switch { BluetoothState.Missing => StrapLine.NoBluetooth, BluetoothState.Off => StrapLine.SwitchedOff, _ => "" };
                if (trouble.Length == 0) await _world.Straps!.SearchAsync(thorough: true, (strap, signal) => Post(() => Found(stop, strap, signal)), either.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (StrapException error)
            {
                Log.Warn($"strap: {error.Message}");
                trouble = "Windows could not search. Switch Bluetooth off and on again, then try once more.";
            }
            Post(() =>
            {
                if (!ReferenceEquals(_searching, stop) || _search is null) return;
                (_searching, _search, _hurry) = (null, _search with { Running = false, Trouble = trouble }, true);
            });
        });
    });

    public void StopSearch() => Post(EndSearch);

    private void EndSearch()
    {
        _searching?.Cancel();
        (_searching, _search, _hurry) = (null, null, true);
    }

    /// <summary>It says so again and again, sometimes with its name and sometimes without.</summary>
    private void Found(CancellationTokenSource search, Strap strap, int signal)
    {
        if (!ReferenceEquals(_searching, search) || _search is null) return;
        var found = _search.Found.ToList();
        var at = found.FindIndex(known => known.Strap.Address == strap.Address);
        if (at < 0) found.Add(new FoundStrap(strap, signal));
        else found[at] = new FoundStrap(strap.Name.Length > 0 ? strap : found[at].Strap, signal);
        (_search, _changed) = (_search with { Found = found }, true);
    }

    public void Choose(Strap strap) => Post(() =>
    {
        EndSearch();
        Store(strap);
        SecretChanged(Strap.Secret);
    });

    /// <summary>Its new address is only for the next start: the line to it stands.</summary>
    private void Moved(Strap strap)
    {
        if (_strap?.IsTheSameAs(strap) != true) return;
        _strap = strap;
        Store(strap);
    }

    private void Store(Strap strap)
    {
        try
        {
            _world.Secrets.Write(Strap.Secret, strap.Stored);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Say("This could not be saved. Is the disk full?");
        }
    }
}
