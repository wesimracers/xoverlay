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

    public static WindowPlaces Load(string own)
    {
        var known = SafeFile.Read(PathIn(own), bytes => JsonSerializer.Deserialize(bytes, WindowPlacesJson.Default.WindowPlaces)) ?? new WindowPlaces();
        known.Places = [.. (known.Places ?? []).Where(place => place is { Screen: not null, Width: >= LeastWidth / 2, Height: >= LeastHeight / 2, Scale: >= 0.5f and <= 10 })];
        return known;
    }

    public void Save(string own) => SafeFile.Write(PathIn(own), JsonSerializer.SerializeToUtf8Bytes(this, WindowPlacesJson.Default.WindowPlaces));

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

    /// <summary>
    /// Exactly where it was, also half outside when he has left it there. When less of it would be seen than then, all of it comes into the picture: another
    /// resolution or scale, the task bar at another edge, the monitor beside it gone.
    /// </summary>
    private static Box On(Screen home, WindowPlace known, IReadOnlyList<Screen> screens)
    {
        var place = new Box(home.Area.X + known.X, home.Area.Y + known.Y, known.Width, known.Height);
        if (known.Scale == home.Scale && Seen(place, screens) >= Math.Max(known.Seen, Catchable)) return place;
        var ((width, height), work) = (SizeOn(home, known), home.Work);
        return new Box(Math.Clamp(place.X, work.X, work.Right - width), Math.Clamp(place.Y, work.Y, work.Bottom - height), width, height);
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

    /// <summary>The window is closed.</summary>
    /// <param name="place">Where it is when it is not maximised.</param>
    /// <param name="covers">What it covers now. That is another monitor when he has sent the maximised one there.</param>
    public void Keep(Box place, Box covers, bool maximised, IReadOnlyList<Screen> screens, Screen main)
    {
        Screen from = Under(place), home = Under(covers);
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

        Screen Under(Box box) => screens.MaxBy(screen => box.Intersect(screen.Area).Area) is { } best && best.Area.Overlaps(box) ? best : main;
    }
}

[JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WindowPlaces))]
public sealed partial class WindowPlacesJson : JsonSerializerContext;
