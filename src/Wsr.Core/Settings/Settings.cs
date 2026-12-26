using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Model;
using Wsr.Core.Overlays;

namespace Wsr.Core.Settings;

/// <summary>
/// Everything the user can choose. Plain fields with the start values written beside them, saved as one readable JSON
/// file. The settings screen changes the master copy; every other thread gets a complete copy that never changes.
/// Logins and keys are not in here: see the secret store.
/// </summary>
public sealed class AppSettings
{
    /// <summary>2: every overlay has its whole size itself, see <see cref="TakeEarlierSizes"/>.</summary>
    public int Format = 2;
    public GeneralSettings General = new();
    public LookSettings Look = new();
    public LimitSettings Limits = new();
    public RaceSettings Race = new();
    /// <summary>By overlay id. Missing = start values.</summary>
    public Dictionary<string, OverlaySettings> Overlays = [];
    /// <summary>The game that the places in <see cref="Overlays"/> belong to: the first one that was played. None = none yet.</summary>
    public Sim FirstGame;
    /// <summary>The places in every other game, by overlay id. They begin as a copy; from then on nothing that is moved in one game moves in another one.</summary>
    public Dictionary<Sim, Dictionary<string, OverlayPlace>> Places = [];
    /// <summary>The driver wants the same places in all games.</summary>
    public bool SamePlaces;
    public ButtonSettings Buttons = new();
    public EngineerSettings Engineer = new();
    public SetupLabSettings SetupLab = new();
    public ShopSettings Shops = new();
    public ShieldSettings Shield = new();
    public ChatSettings Chat = new();
    public StreamSettings Stream = new();
    public RecordingSettings Recording = new();
    public ClipSettings Clip = new();

    /// <summary>Variations of the normal layout, see <see cref="LayoutFor"/>.</summary>
    public List<LayoutSettings> Layouts = [];
    /// <summary>Name of the layout the driver chose by hand, empty = the rules decide.</summary>
    public string FixedLayout = "";

    /// <summary>The layout for this moment, null = the normal one.</summary>
    public LayoutSettings? LayoutFor(Sim game, SessionKind session, string carPath, string classCode)
    {
        // A wheel button may still name one that was deleted.
        if (Layouts.Find(layout => layout.Name == FixedLayout) is { } byHand) return byHand;
        LayoutSettings? best = null;
        var most = 0;
        foreach (var layout in Layouts)
            if (layout.When.Fit(game, session, carPath, classCode) is var fit && fit > most) (best, most) = (layout, fit);
        return best;
    }

    /// <summary>For reading, on any thread. Changes nothing. Overlays that arrive with an update stay off until the driver wants them.</summary>
    /// <param name="game">Whose places it shall have. None = those of the first one.</param>
    public OverlaySettings Overlay(OverlaySpec spec, LayoutSettings? layout = null, Sim game = Sim.None)
    {
        var own = layout?.Overlays.GetValueOrDefault(spec.Id);
        var shared = own ?? Overlays.GetValueOrDefault(spec.Id) ?? new OverlaySettings { On = spec.OnByDefault && !General.FirstRunDone, ShowInGarage = spec.InGarageByDefault, TextSize = spec.HundredPercent };
        var places = own is null ? Places : layout!.Places;
        if (SamePlaces || places.GetValueOrDefault(game == Sim.None ? FirstGame : game)?.GetValueOrDefault(spec.Id) is not { } place) return shared;
        var there = shared.Copy();
        place.PutInto(there);
        return there;
    }

    /// <summary>For changing: only on the master copy. Place, size and whether it is on are those of the first game, see <see cref="Change"/>.</summary>
    public OverlaySettings EditOverlay(OverlaySpec spec) => Overlays.GetValueOrDefault(spec.Id) ?? (Overlays[spec.Id] = Overlay(spec));

    // ---- places in several games ----

    public bool HasOwnPlaces(Sim game) => !SamePlaces && Places.ContainsKey(game);

    /// <summary>A game is played. The first one has the places as they are, every other one begins with a copy of them. True when that is news.</summary>
    public bool Meet(Sim game)
    {
        if (game == Sim.None || game == FirstGame || Places.ContainsKey(game)) return false;
        if (FirstGame == Sim.None) FirstGame = game;
        else Places[game] = Overlays.ToDictionary(overlay => overlay.Key, overlay => OverlayPlace.Of(overlay.Value));
        return true;
    }

    /// <summary>The places that come now were made for this game: an old setup is taken over.</summary>
    public void BeginWith(Sim game)
    {
        if (FirstGame != Sim.None && FirstGame != game) Places[FirstGame] = Overlays.ToDictionary(overlay => overlay.Key, overlay => OverlayPlace.Of(overlay.Value));
        Places.Remove(game);
        FirstGame = game;
    }

    /// <summary>Changes an overlay, only on the master copy: where it is, its size and whether it is on for this game, everything else for all of them.</summary>
    /// <param name="layout">There it gets a copy of its own with the first change. Null = the normal one.</param>
    public void Change(OverlaySpec spec, Sim game, Action<OverlaySettings> change, LayoutSettings? layout = null)
    {
        if (layout is not null)
        {
            ChangeIn(layout, spec, game == Sim.None ? FirstGame : game, change);
            return;
        }
        var normal = EditOverlay(spec);
        if (!HasOwnPlaces(game))
        {
            change(normal);
            return;
        }
        var (here, first) = (Overlay(spec, null, game).Copy(), OverlayPlace.Of(normal));
        change(here);
        Places[game][spec.Id] = OverlayPlace.Of(here);
        first.PutInto(here);
        here.Placed = normal.Placed;
        Overlays[spec.Id] = here;
    }

    /// <summary>A layout that comes in several games would carry the places of one into the others: before anything changes there, each one gets its own.</summary>
    private void ChangeIn(LayoutSettings layout, OverlaySpec spec, Sim game, Action<OverlaySettings> change)
    {
        var (here, isShared) = (Overlay(spec, layout, game).Copy(), SamePlaces || game == Sim.None);
        if (!isShared)
            foreach (var known in Places.Keys.Append(FirstGame)) PlacesIn(known).TryAdd(spec.Id, OverlayPlace.Of(Overlay(spec, layout, known)));
        change(here);
        layout.Overlays[spec.Id] = here;
        if (!isShared) PlacesIn(game)[spec.Id] = OverlayPlace.Of(here);

        Dictionary<string, OverlayPlace> PlacesIn(Sim one) => layout.Places.GetValueOrDefault(one) ?? (layout.Places[one] = []);
    }

    /// <summary>As wide and high as it starts, in all games.</summary>
    public void ForgetShape(OverlaySpec spec, LayoutSettings? layout = null)
    {
        (layout is null ? EditOverlay(spec) : layout.Overlays[spec.Id]).ForgetShape();
        foreach (var places in (layout?.Places ?? Places).Values) places.GetValueOrDefault(spec.Id)?.ForgetShape();
    }

    /// <summary>The size of every overlay, by its id, in every game and every layout.</summary>
    private IEnumerable<(string Id, OverlaySize Size)> Sizes() =>
        Layouts.Select(static layout => layout.Overlays).Append(Overlays).SelectMany(static overlays => overlays.Select(static overlay => (overlay.Key, (OverlaySize)overlay.Value)))
            .Concat(Layouts.SelectMany(static layout => layout.Places.Values).Concat(Places.Values).SelectMany(static places => places.Select(static place => (place.Key, (OverlaySize)place.Value))));

    /// <summary>All overlays, each one as much as the others.</summary>
    public void MakeLarger(float times)
    {
        foreach (var (_, size) in Sizes()) size.TextSize *= times;
    }

    /// <summary>The start size again, everywhere.</summary>
    public void StartAgain(IEnumerable<OverlaySpec> overlays)
    {
        foreach (var spec in overlays)
            foreach (var (id, size) in Sizes())
                if (id == spec.Id) size.StartAgain(spec);
    }

    /// <summary>
    /// The size of all overlays together, as earlier versions had it, goes into that of every single one, and the width that the panel Now had among its options into the one that every overlay has: one
    /// number says how large an overlay is, and on the screen, in OBS and on the phone nothing changes. An older version that reads the file afterwards shows the same size, and so does this one when it reads
    /// what the older one has written: he goes back for a day, or another Windows user of the same folder has not updated yet.
    /// </summary>
    internal void TakeEarlierSizes()
    {
        const string now = "now", width = "width";
        // The phone is a screen of his own and has his look, viewers have another one.
        foreach (var (look, sizes) in new (LookSettings, IEnumerable<OverlaySize>)[] { (Look, Sizes().Select(static one => one.Size).Concat(Stream.Phone.Overlays.Values)), (Stream.Page.Look, Stream.Page.Overlays.Values) })
        {
            foreach (var size in sizes)
            {
                if (look.TextSize is > 0 and < float.PositiveInfinity) size.TextSize *= look.TextSize;
                // One version kept a table from an even earlier one as wide as it had been, and wrote a 0 for that. Its columns were far apart then, and he did not like it.
                if (size.Wide == 0) size.Wide = 1;
            }
            look.TextSize = 1;
        }
        Format = 2;
        foreach (var (overlays, places) in Layouts.Select(static layout => (layout.Overlays, layout.Places)).Append((Overlays, Places)))
        {
            if (overlays.GetValueOrDefault(now) is not { } panel || !panel.Options.Remove(width, out var text) || !float.TryParse(text, out var percent)) continue;
            foreach (var size in places.Values.Select(static place => (OverlaySize?)place.GetValueOrDefault(now)).Append(panel))
                if (size is not null) size.Wide = Math.Clamp(percent, 70, 200) / 100;
        }
    }

    /// <summary>Until 0.1.0 no seconds ahead in Inputs meant: without the other lap. Now that has a choice of its own, and whoever had switched it off does not get it back.</summary>
    internal void TakeEarlierInputs()
    {
        const string inputs = "inputs", ahead = "ahead";
        foreach (var overlays in Layouts.Select(static layout => layout.Overlays).Append(Overlays))
            if (overlays.GetValueOrDefault(inputs) is { } graph && float.TryParse(graph.Options.GetValueOrDefault(ahead), out var seconds) && seconds <= 0)
            {
                graph.Options.Remove(ahead);
                graph.Options["compare"] = "none";
            }
    }

    /// <summary>
    /// The builds before 0.1.0 kept these tables as wide as even earlier ones had drawn them, and wrote that down as a width of his as soon as he touched their size. Their columns stood far apart then, and he did not
    /// like it. More than this it never was, so one that he has pulled wider himself keeps its width.
    /// </summary>
    internal void TakeEarlierWidths()
    {
        foreach (var (id, size) in Sizes())
            if (size.Wide > 1 && size.Wide < id switch { "info" => 1.4f, "weather" or "fuel" => 1.2f, "relative" or "standings" => 1.15f, _ => 1 }) size.Wide = 1;
    }

    /// <summary>On or off everywhere at once: in all games, and in every layout that has its own version of it.</summary>
    public void Switch(OverlaySpec spec, bool on)
    {
        EditOverlay(spec).On = on;
        foreach (var own in Layouts.Select(layout => layout.Overlays.GetValueOrDefault(spec.Id)).OfType<OverlaySettings>()) own.On = on;
        foreach (var places in Places.Values.Concat(Layouts.SelectMany(layout => layout.Places.Values)))
            if (places.TryGetValue(spec.Id, out var place)) place.On = on;
    }

    public AppSettings Copy() => JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(this, SettingsJson.Default.AppSettings), SettingsJson.Default.AppSettings)!;
}

public sealed class GeneralSettings
{
    public bool FirstRunDone;
    /// <summary>Look for a new version once a day. Never during a session, never installs by itself.</summary>
    public bool CheckForUpdates = true;
    /// <summary>The one-time notes the user has read, by id.</summary>
    public List<string> NotesRead = [];
}

public sealed class LookSettings
{
    /// <summary>Empty = the built-in font.</summary>
    public string Font = "";
    /// <summary>Earlier versions had one more size for all overlays together. See <see cref="AppSettings.TakeEarlierSizes"/>: it is 1.</summary>
    public float TextSize = 1;
    /// <summary>Monitor diagonal in inches where Windows reports nonsense (TV, projector), 0 = ask Windows.</summary>
    public float ScreenInches;
    /// <summary>Row height as a multiple of the font size, 0 = automatic.</summary>
    public float RowSpacing;
    /// <summary>Space around and between cells, 1 = normal.</summary>
    public float Padding = 1;
    public bool MetricUnits = true;
    public bool Celsius = true;
    /// <summary>Distance between eyes and screen in centimetres; the text size follows from it.</summary>
    public int EyeDistance = 65;
    public ColorSet Colors = ColorSet.Standard;
    public PlateStyle Plates = PlateStyle.RealPlates;
    /// <summary>Alerts may blink twice a second for one second. Off = always steady.</summary>
    public bool Blinking = true;
    /// <summary>Tables keep still while braking or turning hard.</summary>
    public bool CalmWhenBusy = true;
    /// <summary>Clicks go through overlays to the game.</summary>
    public bool ClickThrough = true;
    /// <summary>Experimental: Windows shows changes only together with the game's next picture.</summary>
    public bool PassiveWindows;
    public bool HideInPitBox;
}

public sealed class LimitSettings
{
    /// <summary>Share of the whole processor in percent. Above it, overlays update less often.</summary>
    public float MaxCpuPercent = 5;
    public int MaxMemoryMb = 4096;
    /// <summary>Keep everything that helps to find a fault, see <see cref="Doctor.DebugBook"/>, and write into the log what the app and every overlay cost.</summary>
    public bool Debug;
    /// <summary>For what it keeps.</summary>
    public int DebugMaxMb = 5000;
}

/// <summary>The point of the monitor an overlay hangs on; it grows away from it.</summary>
public enum Anchor : byte { TopLeft, Top, TopRight, BottomLeft, Bottom, BottomRight }

public sealed class ColumnSettings
{
    public string Id = "";
    public bool On = true;
    /// <summary>Empty = the normal header.</summary>
    public string Header = "";
    /// <summary>Width in digits, 0 = normal.</summary>
    public float Digits;
}

public readonly record struct ResolvedColumn(ColumnSpec Spec, bool On, string Header, float Digits);

/// <summary>How large an overlay is, in one game or in all of them.</summary>
public abstract class OverlaySize
{
    /// <summary>
    /// How large everything in it is drawn: 1 = an ordinary value is 16 arc minutes tall for his eyes. The pixels follow for every monitor from its real size and <see cref="LookSettings.EyeDistance"/>.
    /// Where an overlay starts, and what the pages call 100 %, is <see cref="OverlaySpec.HundredPercent"/>.
    /// </summary>
    public float TextSize = 1;
    /// <summary>
    /// He has made it so many times as wide and as high as its content needs, or as its start size is. What is in it shares the room.
    /// </summary>
    public float Wide = 1, High = 1;
    /// <summary>In pixels, in place of the start size, only for overlays with a free size: from Overlay Manager and from earlier versions. 0 = as it starts. It goes when he changes the size.</summary>
    public int Width, Height;

    /// <summary>As wide and high as it starts.</summary>
    public void ForgetShape() => (Wide, High, Width, Height) = (1, 1, 0, 0);

    public void StartAgain(OverlaySpec spec)
    {
        ForgetShape();
        TextSize = spec.HundredPercent;
    }

    /// <summary>Nothing of this can be seen on the pages: 100 %, and as wide and high as it is by itself.</summary>
    public bool IsStart(OverlaySpec spec) => (PercentOf(spec), Wide, High, Width, Height) == (100, 1, 1, 0, 0);

    /// <summary>What the pages show.</summary>
    public int PercentOf(OverlaySpec spec) => (int)MathF.Round(TextSize / spec.HundredPercent * 100);

    protected void Take(OverlaySize from) => (TextSize, Wide, High, Width, Height) = (from.TextSize, from.Wide, from.High, from.Width, from.Height);
}

public sealed class OverlaySettings : OverlaySize
{
    public bool On;
    /// <summary>Set once the user or the first-run layout has placed it.</summary>
    public bool Placed;
    /// <summary>Id of the monitor, see <see cref="Screen"/>. Empty = the one with the game.</summary>
    public string Monitor = "";
    public Anchor Anchor;
    /// <summary>Distance in pixels from the anchor towards the middle; for Top and Bottom X counts to the right.</summary>
    public int X, Y;
    /// <summary>Most repaints per second, 0 = as designed. Can only slow an overlay down.</summary>
    public int Rate;
    /// <summary>Null = as the overlay was designed.</summary>
    public bool? SeeThrough;
    /// <summary>Also show it whenever the driver is not driving: garage, out of the car, replay.</summary>
    public bool ShowInGarage;
    /// <summary>In the user's order. Columns added by a newer version come at their normal place.</summary>
    public List<ColumnSettings> Columns = [];
    /// <summary>How far they stand apart, 1 = as designed. Like the columns themselves it is the same in every game.</summary>
    public float ColumnSpace = 1;
    /// <summary>Overlay-specific choices by option id. Only values that differ from the start value need to be here.</summary>
    public Dictionary<string, string> Options = [];

    public OverlaySettings Copy() => JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(this, SettingsJson.Default.OverlaySettings), SettingsJson.Default.OverlaySettings)!;

    public void SetSize(OverlaySize from) => Take(from);

    public IReadOnlyList<ResolvedColumn> ColumnsInOrder(OverlaySpec spec)
    {
        var result = new List<ResolvedColumn>(spec.Columns.Count);
        foreach (var chosen in Columns)
            if (spec.Columns.FirstOrDefault(column => column.Id == chosen.Id) is { } known && result.All(done => done.Spec.Id != known.Id))
                result.Add(new ResolvedColumn(known, chosen.On, chosen.Header.Length > 0 ? chosen.Header : known.Header, chosen.Digits > 0 ? Math.Clamp(chosen.Digits, 1, 60) : known.Digits));
        for (var i = 0; i < spec.Columns.Count; i++)
        {
            var column = spec.Columns[i];
            if (result.Any(done => done.Spec.Id == column.Id)) continue;
            result.Insert(Math.Min(i, result.Count), new ResolvedColumn(column, column.OnByDefault, column.Header, column.Digits));
        }
        return result;
    }
}

/// <summary>Where an overlay is in one game, how large, and whether it is on. Drivers have other windows in every game; everything else about an overlay is the same in all.</summary>
public sealed class OverlayPlace : OverlaySize
{
    public bool On;
    public string Monitor = "";
    public Anchor Anchor;
    public int X, Y;

    public static OverlayPlace Of(OverlaySettings from)
    {
        var place = new OverlayPlace { On = from.On, Monitor = from.Monitor, Anchor = from.Anchor, X = from.X, Y = from.Y };
        place.Take(from);
        return place;
    }

    public void PutInto(OverlaySettings settings)
    {
        (settings.On, settings.Placed, settings.Monitor, settings.Anchor, settings.X, settings.Y) = (On, true, Monitor, Anchor, X, Y);
        settings.SetSize(this);
    }
}

/// <summary>Reads and writes the settings file. Comments and trailing commas are accepted, because people edit it by hand.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, RespectNullableAnnotations = true, IncludeFields = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(AppSettings))]
public sealed partial class SettingsJson : JsonSerializerContext;
