using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Util;

namespace Wsr.Core.Settings;

/// <summary>Where the window stood on one monitor when it was closed.</summary>
public sealed class WindowPlace
{
    /// <summary>See <see cref="Overlays.Screen.Id"/>.</summary>
    public string Screen = "";
    /// <summary>In pixels, from the upper left corner of the monitor. Of a maximised window: where it goes back to.</summary>
    public int X, Y, Width, Height;
    /// <summary>Of the monitor on which these pixels were counted.</summary>
    public float Scale = 1;
    public bool Maximised;
    /// <summary>Pixels of it that could be seen: he may have left it half outside.</summary>
    public long Seen;
}

/// <summary>
/// The window opens where it was closed. The first place is the one that counts, the others are for when its monitor is gone. A file of
/// its own in the folder of this Windows user, because the settings may be shared with others who have other monitors.
/// </summary>
public sealed class WindowPlaces
{
    /// <summary>At the first start, and the least that the pages need. At 100 %.</summary>
    public const int StartWidth = 1180, StartHeight = 820, LeastWidth = 860, LeastHeight = 560;
    private const int Most = 8;
    /// <summary>Pixels. Of what is left of a window beside the screen nobody can catch less than that with the mouse.</summary>
    private const long Catchable = 100 * 32;

    public List<WindowPlace> Places = [];
    /// <summary>Its place without being maximised, what it covers, and whether it is maximised: now, and when he had last not touched it yet.</summary>
    private (Box Place, Box Covers, bool Maximised) _stands, _untouched;
    /// <summary>It is not his hand that moves it: it has only just been opened, or a monitor goes or comes.</summary>
    private bool _isNotHim = true, _hasNews;

    public static WindowPlaces Load(string own)
    {
        var known = SafeFile.Read(PathIn(own), bytes => JsonSerializer.Deserialize(bytes, WindowPlacesJson.Default.WindowPlaces)) ?? new WindowPlaces();
        known.Places = [.. (known.Places ?? []).Where(place => place is { Screen: not null, Width: >= LeastWidth / 2, Height: >= LeastHeight / 2, Scale: >= 0.5f and <= 10 })];
        return known;
    }

    private static string PathIn(string own) => Path.Combine(own, "window.json");

    /// <summary>Where it opens now.</summary>
    /// <param name="main">For the first start, and for when none of its monitors is there.</param>
    public (Box Place, bool Maximised) Find(IReadOnlyList<Screen> screens, Screen main)
    {
        foreach (var known in Places)
            if (screens.FirstOrDefault(screen => screen.Id == known.Screen) is { } home) return (On(home, known, screens), known.Maximised);
        return Places is [var last, ..] ? (InTheMiddle(main, SizeOn(main, last)), last.Maximised)
            : (InTheMiddle(main, SizeOn(main, new WindowPlace { Width = StartWidth, Height = StartHeight })), false);
    }

    private static Box On(Screen home, WindowPlace known, IReadOnlyList<Screen> screens)
    {
        if (IsFree(home, known, screens, out var place)) return place;
        var ((width, height), work) = (SizeOn(home, known), home.Work);
        return new Box(Math.Clamp(place.X, work.X, work.Right - width), Math.Clamp(place.Y, work.Y, work.Bottom - height), width, height);
    }

    /// <summary>
    /// It can stand exactly where it was, also half outside when he has left it there. When less of it would be seen than then, or on another monitor than its own, all of it
    /// has to come into the picture: another resolution or scale, the task bar at another edge, the monitor beside it gone.
    /// </summary>
    private static bool IsFree(Screen home, WindowPlace known, IReadOnlyList<Screen> screens, out Box place)
    {
        place = new Box(home.Area.X + known.X, home.Area.Y + known.Y, known.Width, known.Height);
        return known.Scale == home.Scale && Under(place, screens) == home && Seen(place, screens) >= Math.Max(known.Seen, Catchable);
    }

    private static (int Width, int Height) SizeOn(Screen screen, WindowPlace known) =>
        (Math.Min((int)MathF.Round(known.Width * screen.Scale / known.Scale), screen.Work.Width), Math.Min((int)MathF.Round(known.Height * screen.Scale / known.Scale), screen.Work.Height));

    /// <summary>But left of where the standings are at first: overlays lie above it, and that one would hide the button that closes it.</summary>
    private static Box InTheMiddle(Screen screen, (int Width, int Height) size)
    {
        const float standings = 0.77f;
        var work = screen.Work;
        var x = Math.Max(0, Math.Min((work.Width - size.Width) / 2, (int)(work.Width * standings) - size.Width));
        return new Box(work.X + x, work.Y + ((work.Height - size.Height) / 2), size.Width, size.Height);
    }

    private static long Seen(Box place, IReadOnlyList<Screen> screens) => screens.Sum(screen => place.Intersect(screen.Work).Area);

    /// <summary>The monitor that has most of it. What lies beside all of them belongs to the first one.</summary>
    private static Screen Under(Box place, IReadOnlyList<Screen> screens) => screens.MaxBy(screen => (place.Intersect(screen.Area).Area, screen.Primary))!;

    // ---- while it is open: nothing is written then ----

    /// <summary>He has moved it, or Windows has. A minimised one is still where it was before.</summary>
    /// <param name="covers">What it covers now, maximised or not.</param>
    public void Follow(Box covers, bool maximised)
    {
        _stands = maximised ? _stands with { Covers = covers, Maximised = true } : (covers, covers, false);
        if (_isNotHim) _untouched = _stands;
    }

    /// <summary>
    /// Windows has other monitors now, or one with other pixels, and moves the window out of the way. What he had chosen counts for those that were there before. Where
    /// Windows puts it is no choice of his: when he closes it there, it still goes back as soon as the monitor does.
    /// </summary>
    /// <param name="before">The monitors as they were.</param>
    public void DeskChanges(IReadOnlyList<Screen> before)
    {
        Remember(before);
        _isNotHim = true;
    }

    /// <summary>Windows is done with it. From now on it is he who moves it.</summary>
    public void IsHis() => _isNotHim = false;

    /// <summary>The window closes. Where he has not touched it nothing is new and nothing is written, so it also goes back to a monitor that was gone this time.</summary>
    public void Close(string own, IReadOnlyList<Screen> screens)
    {
        // All is as it was before, and Windows has left the window where it had pushed it. So that is where he closes it.
        if (Places is [var his, ..] && screens.FirstOrDefault(screen => screen.Id == his.Screen) is { } home && IsFree(home, his, screens, out var place) && place != _stands.Place) _untouched = default;
        Remember(screens);
        if (_hasNews) SafeFile.Write(PathIn(own), JsonSerializer.SerializeToUtf8Bytes(this, WindowPlacesJson.Default.WindowPlaces));
    }

    private void Remember(IReadOnlyList<Screen> screens)
    {
        if (_stands == _untouched || screens.Count == 0) return;
        Keep(_stands.Place, _stands.Covers, _stands.Maximised, screens);
        (_untouched, _hasNews) = (_stands, true);
    }

    /// <param name="place">Where it is when it is not maximised.</param>
    /// <param name="covers">That is on another monitor when he has sent the maximised one there.</param>
    private void Keep(Box place, Box covers, bool maximised, IReadOnlyList<Screen> screens)
    {
        Screen from = Under(place, screens), home = Under(covers, screens);
        var there = place.Offset(-from.Area.X, -from.Area.Y);
        var now = new WindowPlace
        {
            Screen = home.Id, Scale = from.Scale, X = there.X, Y = there.Y, Width = there.Width, Height = there.Height, Maximised = maximised,
            Seen = Seen(there.Offset(home.Area.X, home.Area.Y), screens),
        };
        // A monitor that is gone just now stays in front: as soon as it is back, the window is on it again.
        List<WindowPlace> gone = [.. Places.TakeWhile(known => screens.All(screen => screen.Id != known.Screen)).TakeLast(Most - 1)];
        var others = Places.Where(known => known.Screen != home.Id && !gone.Contains(known));
        Places = [.. gone, now, .. others.Take(Most - 1 - gone.Count)];
    }
}

[JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WindowPlaces))]
public sealed partial class WindowPlacesJson : JsonSerializerContext;
