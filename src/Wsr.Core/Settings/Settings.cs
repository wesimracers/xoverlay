using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Overlays;

namespace Wsr.Core.Settings;

/// <summary>
/// Everything the user can choose. Plain fields with the start values written beside them, saved as one readable JSON
/// file. The settings screen changes the master copy; every other thread gets a complete copy that never changes.
/// Logins and keys are not in here: see the secret store.
/// </summary>
public sealed class AppSettings
{
    public int Format = 1;
    public GeneralSettings General = new();
    public LookSettings Look = new();
    public LimitSettings Limits = new();
    public RaceSettings Race = new();
    /// <summary>By overlay id. Missing = start values.</summary>
    public Dictionary<string, OverlaySettings> Overlays = [];
    public ButtonSettings Buttons = new();
    public EngineerSettings Engineer = new();
    public SetupLabSettings SetupLab = new();
    public ShopSettings Shops = new();
    public ShieldSettings Shield = new();
    public ChatSettings Chat = new();
    public StreamSettings Stream = new();
    public RecordingSettings Recording = new();

    /// <summary>Variations of the normal layout, see <see cref="LayoutFor"/>.</summary>
    public List<LayoutSettings> Layouts = [];
    /// <summary>Name of the layout the driver chose by hand, empty = the rules decide.</summary>
    public string FixedLayout = "";

    /// <summary>The layout for this moment, null = the normal one.</summary>
    public LayoutSettings? LayoutFor(Model.Sim game, Model.SessionKind session, string carPath, string classCode)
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
    public OverlaySettings Overlay(OverlaySpec spec, LayoutSettings? layout = null) =>
        layout?.Overlays.GetValueOrDefault(spec.Id) ?? Overlays.GetValueOrDefault(spec.Id) ?? new OverlaySettings { On = spec.OnByDefault && !General.FirstRunDone, ShowInGarage = spec.InGarageByDefault };

    /// <summary>For changing: only on the master copy.</summary>
    public OverlaySettings EditOverlay(OverlaySpec spec) => Overlays.GetValueOrDefault(spec.Id) ?? (Overlays[spec.Id] = Overlay(spec));

    public AppSettings Copy() => JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(this, SettingsJson.Default.AppSettings), SettingsJson.Default.AppSettings)!;
}

public sealed class GeneralSettings
{
    public bool FirstRunDone;
    public bool StartHidden = true;
    /// <summary>Look for a new version once a day. Never during a session, never installs by itself.</summary>
    public bool CheckForUpdates = true;
    /// <summary>The one-time notes the user has read, by id.</summary>
    public List<string> NotesRead = [];
}

public sealed class LookSettings
{
    /// <summary>Empty = the built-in font.</summary>
    public string Font = "";
    /// <summary>1 = an ordinary value is 16 arc minutes tall for the eyes. The pixels follow for every monitor from its real size and <see cref="EyeDistance"/>.</summary>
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
    public bool Debug;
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

public sealed class OverlaySettings
{
    public bool On;
    /// <summary>Set once the user or the first-run layout has placed it.</summary>
    public bool Placed;
    /// <summary>Id of the monitor, see <see cref="Screen"/>. Empty = the one with the game.</summary>
    public string Monitor = "";
    public Anchor Anchor;
    /// <summary>Distance in pixels from the anchor towards the middle; for Top and Bottom X counts to the right.</summary>
    public int X, Y;
    /// <summary>In pixels, only for overlays with a free size. 0 = the start size, which follows the text size.</summary>
    public int Width, Height;
    /// <summary>Most repaints per second, 0 = as designed. Can only slow an overlay down.</summary>
    public int Rate;
    /// <summary>Compared with the other overlays: 1.2 = a fifth larger.</summary>
    public float TextSize = 1;
    /// <summary>Null = as the overlay was designed.</summary>
    public bool? SeeThrough;
    /// <summary>Also show it whenever the driver is not driving: garage, out of the car, replay.</summary>
    public bool ShowInGarage;
    /// <summary>In the user's order. Columns added by a newer version come at their normal place.</summary>
    public List<ColumnSettings> Columns = [];
    /// <summary>Overlay-specific choices by option id. Only values that differ from the start value need to be here.</summary>
    public Dictionary<string, string> Options = [];

    public OverlaySettings Copy() => JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(this, SettingsJson.Default.OverlaySettings), SettingsJson.Default.OverlaySettings)!;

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

/// <summary>Reads and writes the settings file. Comments and trailing commas are accepted, because people edit it by hand.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, RespectNullableAnnotations = true, IncludeFields = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(AppSettings))]
public sealed partial class SettingsJson : JsonSerializerContext;
