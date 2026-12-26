namespace Wsr.Core.Model;

/// <summary>The words by which a racing class is known, wherever they stand: in the name of the class, of a car, or of the folder of a car.</summary>
public static class ClassWords
{
    /// <summary>Longer words first: "LMP2 PRO" is no "LMP2".</summary>
    private static readonly (string Code, string[] Words)[] Known =
    [
        ("GTP", ["GTP"]), ("HY", ["HYPER", "LMH", "LMDH"]), ("P2P", ["LMP2 PRO", "LMP2_ELMS"]), ("P2", ["LMP2", "P217"]), ("P3P", ["LMP3 PRO"]), ("P3", ["LMP3", "P320", "LMP 3"]), ("GTE", ["GTE", "GTLM"]),
        ("PRO", ["GTD PRO", "GTDPRO"]), ("GT3", ["GT3", "GTD", "IMSA23"]), ("GT4", ["GT4"]), ("TCR", ["TCR"]), ("CUP", ["CUP", "PCUP"]),
    ];

    /// <summary>The short code of the class that a text names, "" when it names none.</summary>
    public static string CodeIn(string text)
    {
        foreach (var (code, words) in Known)
            foreach (var word in words)
                if (text.Contains(word, StringComparison.OrdinalIgnoreCase)) return code;
        return "";
    }
}
