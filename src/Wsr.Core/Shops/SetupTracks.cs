namespace Wsr.Core.Shops;

/// <summary>A place to race, whatever its layout is: the setups of all layouts share one folder.</summary>
/// <param name="Code">The name for a new folder, "ROA".</param>
/// <param name="Name">"Road America".</param>
public sealed record SetupTrack(string Code, string Name);

/// <summary>Finds the track in names of folders, files and in the games' own names for it. The facts are in setup-tracks.txt.</summary>
public static class SetupTracks
{
    private const int MostTogether = 5, LongWord = 6;

    /// <summary>What may follow a short word directly: "monzagp". Behind a long one anything may.</summary>
    private const string Layouts = "gp rc road oval full national international indy boot short long classic combined moto roval";

    /// <summary>What may stand beside a track in the name of its folder without making it the folder of something else.</summary>
    private static readonly HashSet<string> Surroundings = [.. ($"{Layouts} grand prix course club endurance motorcycle 24h chicane chicanes no without with and wec layout track tracks circuit circuito speedway superspeedway raceway " +
        "autodromo nazionale internazionale internacional motor motorsport motorsports sports car street park arena ring world center resort mobility at the of de des du del la le e").Split(' ')];

    private static readonly HashSet<string> Endings = [.. Layouts.Split(' ')];
    private static readonly Known[] Table = [.. NameWords.Table("setup-tracks.txt").Select(line => new Known(line))];

    public static IReadOnlyList<SetupTrack> All { get; } = [.. Table.Select(known => known.Track)];

    /// <summary>The track a folder is meant for, by its code or its name. Null when it says something else as well: "25S1W08-GnG-Sebring" is the folder of a shop.</summary>
    public static SetupTrack? OfFolder(string folder)
    {
        if (Table.FirstOrDefault(known => known.Codes.Contains(folder.Trim(), StringComparer.OrdinalIgnoreCase)) is { } coded) return coded.Track;
        var words = NameWords.Of(folder);
        var taken = new bool[words.Length];
        return Find(words, taken, shopCodes: false) is { Track: { } track } && !words.Where((word, i) => !taken[i] && !Surroundings.Contains(word) && !word.All(char.IsAsciiDigit)).Any() ? track : null;
    }

    /// <summary>The one track that a text names, null when it names none or several.</summary>
    public static SetupTrack? In(string text)
    {
        var words = NameWords.Of(text);
        return Find(words, new bool[words.Length], shopCodes: false)?.Track;
    }

    /// <summary>A track that is newer than this version of the app gets the first letters of its name.</summary>
    internal static SetupTrack New(string name) => new(string.Concat(name.Where(char.IsAsciiLetterOrDigit).Take(3)).ToUpperInvariant(), name);

    /// <summary>Null for a code that is not in the table.</summary>
    internal static SetupTrack? ByCode(string code) => All.FirstOrDefault(track => track.Code == code);

    /// <summary>0 when the folder has the usual code of the track, more for its other codes, most for its name in words.</summary>
    internal static int PlaceOfCode(SetupTrack track, string folder) => Array.Find(Table, known => known.Track == track)?.Codes is { } codes && Array.FindIndex(codes, code => code.Equals(folder, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at ? at : int.MaxValue;

    /// <summary>Null when no track is named. When several are, the answer has no track: then nobody can know.</summary>
    /// <param name="taken">Words that mean something else already. Those that name the track are added.</param>
    /// <param name="shopCodes">The name is from a shop that writes tracks as codes.</param>
    internal static Found? Find(string[] words, bool[] taken, bool shopCodes)
    {
        var all = new List<(Known Known, int From, int Until, int Letters, bool GivesWay, bool IsCode)>();
        for (var from = 0; from < words.Length; from++)
        {
            var together = "";
            for (var until = from; until < words.Length && until < from + MostTogether && !taken[until]; until++)
            {
                var before = together.Length;
                together += words[until];
                foreach (var known in Table)
                {
                    foreach (var (word, givesWay) in known.Words)
                        if (word.Length > before && together.StartsWith(word, StringComparison.Ordinal) && MayFollow(word, together[word.Length..])) all.Add((known, from, until, word.Length, givesWay, false));
                    if (!shopCodes || until > from) continue;
                    foreach (var code in known.ShopCodes)
                        if (together.StartsWith(code, StringComparison.Ordinal) && IsNumber(together.AsSpan(code.Length), orNothing: true)) all.Add((known, from, until, code.Length, true, true));
                }
            }
        }
        if (all.Count == 0) return null;
        // "Road Atlanta" is not Atlanta.
        all.RemoveAll(one => all.Exists(other => other.Known != one.Known && other.Letters > one.Letters && other.From <= one.From && other.Until >= one.Until));
        var isClear = all.Exists(one => !one.GivesWay);
        // A code beside a clear name is something else: "R8 LMS" is a car.
        if (isClear) all.RemoveAll(one => one.IsCode);
        foreach (var one in all) Array.Fill(taken, true, one.From, one.Until - one.From + 1);
        if (isClear) all.RemoveAll(one => one.GivesWay);
        return new Found(all.TrueForAll(one => one.Known == all[0].Known) ? all[0].Known.Track : null);
    }

    /// <summary>It says something about the layout or the kind of place, and nothing about which one.</summary>
    internal static bool SaysLittle(string word) => Surroundings.Contains(word);

    /// <param name="Track">Null = the text names several.</param>
    internal readonly record struct Found(SetupTrack? Track);

    /// <summary>"spa24h", "necw9".</summary>
    private static bool MayFollow(string word, string rest) => rest.Length == 0 || word.Length >= LongWord || Endings.Contains(rest) || IsNumber(rest.AsSpan().TrimStart('w').TrimEnd('h'), orNothing: false);

    private static bool IsNumber(ReadOnlySpan<char> text, bool orNothing) => text.Length > 0 ? !text.ContainsAnyExceptInRange('0', '9') : orNothing;

    private sealed class Known(string[] line)
    {
        public string[] Codes { get; } = line[0].Split(' ');
        public (string Word, bool GivesWay)[] Words { get; } = [.. line[2].Split(' ').Select(word => (word.TrimEnd('~'), word.EndsWith('~')))];
        public string[] ShopCodes { get; } = line.Length > 3 ? line[3].Split(' ') : [];
        public SetupTrack Track => field ??= new SetupTrack(Codes[0], line[1]);
    }
}
