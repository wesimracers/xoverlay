using Wsr.Core.Drawing;
using Wsr.Core.Model;

namespace Wsr.Core.Overlays;

public enum PlateStyle : byte
{
    /// <summary>The colours of the plates on the real cars.</summary>
    RealPlates,
    /// <summary>The colours the game itself uses in this session.</summary>
    SameAsGame,
}

/// <summary>How a class is shown.</summary>
/// <param name="Code">At most four letters, for example "GT3".</param>
/// <param name="Notches">1 for the fastest class of the session, up to 4: the second cue beside the colour.</param>
public readonly record struct ClassPlate(string Code, Rgba Plate, Rgba Ink, int Notches)
{
    /// <summary>For a sentence. "Behind P2" would be behind the second one in the race.</summary>
    public string Word => Code switch { "P2" => "LMP2", "P2P" => "LMP2 PRO", "P3" => "LMP3", "P3P" => "LMP3 PRO", _ => Code };
}

/// <summary>Class colours and short names.</summary>
public static class ClassPlates
{
    private static readonly Dictionary<string, int> Plates = new()
    {
        ["GTP"] = 0xF2F4F7, ["HY"] = 0xD81E3C, ["P2P"] = 0x4B52F2, ["P2"] = 0x6BA6F2, ["P3P"] = 0xD9B45A, ["P3"] = 0xF08A24, ["GTE"] = 0xF7E733, ["PRO"] = 0xD81E3C, ["GT3"] = 0x3DDC8A, ["GT4"] = 0x1FA6C2,
        ["TCR"] = 0xD42A86, ["CUP"] = 0x9C7DFF,
    };

    public static ClassPlate For(DriverEntry driver, PlateStyle style, int rankFromFastest)
    {
        var notches = Math.Clamp(rankFromFastest, 1, 4);
        var code = CodeOf(driver.ClassName, driver.CarName);
        // A class without a colour of its own takes that of the game: two grey ones beside each other look like one.
        if (!Plates.TryGetValue(code, out var plate) || (style == PlateStyle.SameAsGame && driver.ClassColor >= 0)) plate = driver.ClassColor >= 0 ? driver.ClassColor : 0x8C96A5;
        var color = Rgba.Rgb(plate);
        return new ClassPlate(code, color, color.ReadableInk, notches);
    }

    /// <summary>Asked for every row of every picture, so each pair of names is searched once.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string ClassName, string CarName), string> Seen = new();

    private static string CodeOf(string className, string carName) => Seen.GetOrAdd((className, carName), static names => Search(names.ClassName, names.CarName));

    private static string Search(string className, string carName)
    {
        if (ClassWords.CodeIn(className) is { Length: > 0 } known) return known;
        // Short enough already: the class "MX5" is no "CUP", though its car is called one.
        if (className.Length is > 0 and <= 4) return className.ToUpperInvariant();
        if (ClassWords.CodeIn(carName) is { Length: > 0 } ofTheCar) return ofTheCar;
        var name = className.Length > 0 ? className : carName;
        return name[..Math.Min(4, name.Length)].ToUpperInvariant();
    }
}
