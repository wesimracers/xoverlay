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
    private static readonly (string Code, int Plate, string[] Words)[] Known =
    [
        ("GTP", 0xF2F4F7, ["GTP"]),
        ("HY", 0xD81E3C, ["HYPER", "LMH", "LMDH"]),
        ("P2P", 0x4B52F2, ["LMP2 PRO", "LMP2_ELMS"]),
        ("P2", 0x6BA6F2, ["LMP2", "P217"]),
        ("P3P", 0xD9B45A, ["LMP3 PRO"]),
        ("P3", 0xF08A24, ["LMP3", "P320", "LMP 3"]),
        ("GTE", 0xF7E733, ["GTE", "GTLM"]),
        ("PRO", 0xD81E3C, ["GTD PRO", "GTDPRO"]),
        ("GT3", 0x3DDC8A, ["GT3", "GTD", "IMSA23"]),
        ("GT4", 0x1FA6C2, ["GT4"]),
        ("TCR", 0xD42A86, ["TCR"]),
        ("CUP", 0x9C7DFF, ["CUP", "PCUP"]),
    ];

    public static ClassPlate For(DriverEntry driver, PlateStyle style, int rankFromFastest)
    {
        var notches = Math.Clamp(rankFromFastest, 1, 4);
        var (code, plate) = Look(driver.ClassName, driver.CarName);
        if (style == PlateStyle.SameAsGame && driver.ClassColor >= 0) plate = driver.ClassColor;
        var color = Rgba.Rgb(plate);
        return new ClassPlate(code, color, color.ReadableInk, notches);
    }

    /// <summary>Asked for every row of every picture, so each pair of names is searched once.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string ClassName, string CarName), (string Code, int Plate)> Seen = new();

    private static (string Code, int Plate) Look(string className, string carName) => Seen.GetOrAdd((className, carName), static names => Search(names.ClassName, names.CarName));

    private static (string Code, int Plate) Search(string className, string carName)
    {
        foreach (var text in (ReadOnlySpan<string>)[className, carName])
            foreach (var (code, plate, words) in Known)
                foreach (var word in words)
                    if (text.Contains(word, StringComparison.OrdinalIgnoreCase)) return (code, plate);
        var name = className.Length > 0 ? className : carName;
        return (name.Length <= 4 ? name.ToUpperInvariant() : name[..4].ToUpperInvariant(), 0x8C96A5);
    }
}
