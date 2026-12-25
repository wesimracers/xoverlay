using System.Collections.Concurrent;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>Races for the table overlays, and their pictures as texts with places.</summary>
internal static class TablesStage
{
    /// <summary>Three classes, the driver in the middle of the slowest one.</summary>
    public static readonly DemoScript Script = DemoScript.Busy with { Field = [(DemoScript.Gtp, 6), (DemoScript.Lmp2, 5), (DemoScript.Gt3, 14)], Player = 19 };
    private static readonly ConcurrentDictionary<(Sim, double), Lazy<OverlayContext>> Races = new();

    public static IReadOnlyList<Overlay> Tables => [.. AllOverlays.Create().Where(overlay => overlay is StandingsOverlay or RelativeOverlay or SectorsOverlay or InfoOverlay or WeatherOverlay or FuelOverlay or TyresOverlay)];

    /// <summary>The same race for every test that only looks at it.</summary>
    public static OverlayContext Shared(Sim sim = Sim.IRacing, double seconds = 420) => Races.GetOrAdd((sim, seconds), key => new(() => Play(Script with { Sim = key.Item1 }, key.Item2))).Value;

    /// <summary>A race of its own, played up to a moment. Half-second steps are enough for the laps long ago.</summary>
    /// <param name="each">Before the race state sees a frame.</param>
    /// <param name="after">When it has.</param>
    public static OverlayContext Play(DemoScript script, double seconds, Action<Frame>? each = null, Func<RaceInfo, RaceInfo>? change = null, Action<OverlayContext>? after = null)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var context = new OverlayContext(race);
        var simulator = new RaceSimulator(script);
        var frame = new Frame();
        RaceInfo? from = null, info = null;
        while (simulator.Time < seconds)
        {
            simulator.Step(simulator.Time < seconds - 100 ? 0.5 : 0.05, frame);
            if (!ReferenceEquals(from, simulator.Info)) (from, info) = (simulator.Info, change?.Invoke(simulator.Info) ?? simulator.Info);
            each?.Invoke(frame);
            race.Update(frame, info!);
            after?.Invoke(context);
        }
        return context;
    }

    /// <summary>One car on lap 18, everything else unknown. What a test wants to be known it puts in by hand.</summary>
    public static OverlayContext Alone(Sim sim = Sim.IRacing, SessionKind kind = SessionKind.Race, string className = "GT3", Action<Frame>? show = null, IReadOnlyList<DriverEntry>? drivers = null)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var info = new RaceInfo
        {
            Sim = sim, SessionId = 1, Version = 1, Sessions = [new SessionItem(0, kind, "", 3600, -1)], Track = new TrackInfo { Key = "stage", LengthMetres = 5000 },
            Drivers = [new DriverEntry { EntryId = 1, Name = "Me", CarNumber = "7", ClassId = 3, ClassName = className, ClassSpeed = 50, ReferenceLap = 110, CarName = "Porsche 911 GT3 R" }, .. drivers ?? []],
        };
        var frame = new Frame { Sim = sim, SessionId = 1, SessionIndex = 0, Phase = SessionPhase.Racing, PlayerIndex = 0, CarCount = 1 };
        frame.Cars[0] = CarSample.Unknown with { Spot = TrackSpot.OnTrack, LapFraction = 0.4f, LapsCompleted = 17, Lap = 18, ClassPosition = 1, Position = 1 };
        for (var clock = 100.0; clock < 110; clock++)
        {
            (frame.Clock, frame.SessionTime, frame.Cars[0].SeenAt) = (clock, clock, clock);
            show?.Invoke(frame);
            race.Update(frame, info);
        }
        return new OverlayContext(race);
    }

    /// <summary>What a module would have worked out.</summary>
    public static void Put(object module, string property, object value) => module.GetType().GetProperty(property)!.SetValue(module, value);

    public static TablePicture Draw(Overlay overlay, OverlayContext context, OverlaySettings? settings = null, LookSettings? look = null, float pixels = 19, FontSet? fonts = null)
    {
        fonts ??= new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var style = new OverlayStyle(overlay.Spec, settings ?? new OverlaySettings(), look ?? new LookSettings(), context.Race.Info, fonts, pixels);
        var (width, height) = overlay.Measure(context, style);
        return new TablePicture(overlay, context, style, fonts, width, height);
    }

    public static OverlaySettings With(params (string Option, string Value)[] options) => new() { Options = options.ToDictionary(option => option.Option, option => option.Value) };
}

internal readonly record struct TableText(string Text, Box Box, SizedFont Font, Rgba Color, TextAlign Align)
{
    /// <summary>Where the ink begins: texts at the right edge of their cell start late.</summary>
    public int Left => Align == TextAlign.Right ? Box.Right - (int)Font.Measure(Text) : Align == TextAlign.Center ? Box.X + ((Box.Width - (int)Font.Measure(Text)) / 2) : Box.X;

    public bool Covers(in TableText other) => other != this && Left + 1 < other.Left + Other(other) && other.Left + 1 < Left + Other(this) && Math.Abs(Box.Y + (Box.Height / 2) - other.Box.Y - (other.Box.Height / 2)) < Font.CapHeight;

    private static int Other(in TableText text) => (int)text.Font.Measure(text.Text);
}

/// <summary>An overlay with its window: draws again and again like the app, and tells what is written where.</summary>
internal sealed class TablePicture
{
    private readonly Overlay _overlay;
    private readonly OverlayContext _context;
    private DisplayList _now = new(), _before = new();

    public TablePicture(Overlay overlay, OverlayContext context, OverlayStyle style, FontSet fonts, int width, int height)
    {
        (_overlay, _context, Style, Fonts, Width, Height) = (overlay, context, style, fonts, width, height);
        Again();
    }

    public OverlayStyle Style { get; }
    public FontSet Fonts { get; }
    public int Width { get; }
    public int Height { get; }
    public DisplayList List => _now;

    /// <summary>The next picture. Returns what must be painted again.</summary>
    public DirtyRegion Again()
    {
        (_now, _before) = (_before, _now);
        _now.Begin(Width, Height, Style.Background);
        _overlay.Compose(_context, Style, _now);
        var changed = new DirtyRegion();
        changed.Compare(_before, _now);
        return changed;
    }

    public List<TableText> Texts
    {
        get
        {
            var texts = new List<TableText>();
            foreach (ref readonly var command in _now.Commands)
                if (command.Kind == DrawKind.Text) texts.Add(new TableText(_now.TextOf(command).ToString(), command.Box, Fonts.ById(command.Resource), command.Color, command.Align));
            return texts;
        }
    }

    /// <summary>Everything that is written, line by line from left to right.</summary>
    public string[] Lines => [.. Texts.GroupBy(text => text.Box.Y + (text.Box.Height / 2)).OrderBy(line => line.Key).Select(line => string.Join(' ', line.OrderBy(text => text.Left).Select(text => text.Text)))];

    public string Line(string startsWith) => Lines.First(line => line.StartsWith(startsWith, StringComparison.Ordinal));

    public TableText Find(string text) => Texts.First(known => known.Text == text);

    public bool Shows(string text) => Texts.Exists(known => known.Text == text);

    public int Count(DrawKind kind, Rgba color)
    {
        var count = 0;
        foreach (ref readonly var command in _now.Commands)
            if (command.Kind == kind && command.Color == color) count++;
        return count;
    }
}

/// <summary>Like Verdana: the same digits as ours, but wide capitals and signs.</summary>
/// <param name="wide">These letters are wider by the factor.</param>
internal sealed class WideFonts(string wide, float factor) : IFontSource
{
    private readonly BuiltInFonts _ours = new();

    public IFontFace? Find(string family, int weight) => family == "Wide" ? new Face(_ours.Find(BuiltInFonts.Family, weight)!, wide, factor) : null;

    private sealed class Face(IFontFace ours, string wide, float factor) : IFontFace
    {
        private readonly HashSet<int> _wide = [.. wide.Select(letter => ours.GlyphIndex(letter))];
        public string Family => "Wide";
        public int Weight => ours.Weight;
        public float UnitsPerEm => ours.UnitsPerEm;
        public float Ascent => ours.Ascent;
        public float Descent => ours.Descent;
        public float CapHeight => ours.CapHeight;
        public float XHeight => ours.XHeight;
        public int GlyphIndex(int codepoint) => ours.GlyphIndex(codepoint);
        public float Advance(int glyph) => ours.Advance(glyph) * (_wide.Contains(glyph) ? factor : 1);
        public void Outline(int glyph, IOutlineSink sink) => ours.Outline(glyph, sink);
    }
}
