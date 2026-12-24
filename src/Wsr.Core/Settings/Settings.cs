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
    public ShieldSettings Shield = new();
    public ChatSettings Chat = new();
    public StreamSettings Stream = new();
    public RecordingSettings Recording = new();

    public OverlaySettings Overlay(OverlaySpec spec)
    {
        if (Overlays.TryGetValue(spec.Id, out var known)) return known;
        return Overlays[spec.Id] = new OverlaySettings { On = spec.OnByDefault, ShowInGarage = spec.InGarageByDefault };
    }

    public AppSettings Copy() => JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(this, SettingsJson.Default.AppSettings), SettingsJson.Default.AppSettings)!;
}

public sealed class GeneralSettings
{
    public bool FirstRunDone;
    public bool StartWithWindows;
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
    /// <summary>Size of an ordinary value in pixels at 100%.</summary>
    public int FontSize = 15;
    /// <summary>Row height as a multiple of the font size, 0 = automatic.</summary>
    public float RowSpacing;
    /// <summary>Space around and between cells, 1 = normal.</summary>
    public float Padding = 1;
    public bool MetricUnits = true;
    public bool Celsius = true;
    /// <summary>Distance between eyes and screen in centimetres; the size helper works out <see cref="FontSize"/> from it.</summary>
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

public enum Corner4 : byte { TopLeft, TopRight, BottomLeft, BottomRight }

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
    /// <summary>Position of the anchor corner in screen pixels. The overlay grows away from this corner.</summary>
    public int X, Y;
    public Corner4 Anchor;
    /// <summary>In pixels at 100%. 0 = as large as the content needs.</summary>
    public int Width, Height;
    /// <summary>Most repaints per second, 0 = as designed. Can only slow an overlay down.</summary>
    public int Rate;
    /// <summary>0 = the general size.</summary>
    public int FontSize;
    /// <summary>Null = as the overlay was designed.</summary>
    public bool? SeeThrough;
    /// <summary>Also show it whenever the driver is not driving: garage, out of the car, replay.</summary>
    public bool ShowInGarage;
    /// <summary>In the user's order. Columns added by a newer version come at their normal place.</summary>
    public List<ColumnSettings> Columns = [];
    /// <summary>Overlay-specific choices by option id. Only values that differ from the start value need to be here.</summary>
    public Dictionary<string, string> Options = [];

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
[JsonSourceGenerationOptions(WriteIndented = true, IncludeFields = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(AppSettings))]
public sealed partial class SettingsJson : JsonSerializerContext;
