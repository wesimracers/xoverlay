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
    private const string Layouts = "gp rc road oval full national international indy boot short long classic combined moto roval endurance";

    /// <summary>What may stand beside a track in the name of its folder without making it the folder of something else.</summary>
    private static readonly HashSet<string> Surroundings = [.. ($"{Layouts} grand prix course club motorcycle 24h chicane chicanes no without with and wec layout track tracks circuit circuito speedway superspeedway raceway " +
        "autodromo nazionale internazionale internacional motor motorsport motorsports sports car street park arena ring world center resort mobility at the of de des du del la le e").Split(' ')];

    private static readonly HashSet<string> Endings = [.. Layouts.Split(' ')];
    private static readonly Known[] Table = [.. NameWords.Table("setup-tracks.txt").Select(line => new Known(line))];

    public static IReadOnlyList<SetupTrack> All { get; } = [.. Table.Select(known => known.Track)];

    /// <summary>The track a folder is meant for, by its code or its name. Null when it says something else as well: "25S1W08-GnG-Sebring" is the folder of a shop.</summary>
    public static SetupTrack? OfFolder(string folder)
    {
        if (OfCode(folder.Trim()) is { } coded) return coded;
        var words = NameWords.Of(folder);
        var taken = new bool[words.Length];
        return Find(words, taken)?.Tracks is [var track] && !words.Where((word, i) => !taken[i] && !Surroundings.Contains(word) && !word.All(char.IsAsciiDigit)).Any() ? track : null;
    }

    /// <summary>The one track that a text names, null when it names none or several.</summary>
    public static SetupTrack? In(string text)
    {
        var words = NameWords.Of(text);
        return Find(words, new bool[words.Length])?.Tracks is [var track] ? track : null;
    }

    /// <summary>
    /// A track that is newer than this version of the app gets the first letters of its name: three, or more when they are the
    /// code of another track ("MON" is Monza, not Mont-Tremblant) or a word that Windows keeps for itself. Null when it has none.
    /// </summary>
    internal static SetupTrack? New(string name)
    {
        var letters = string.Concat(NameWords.Of(name)).ToUpperInvariant();
        var length = 3;
        while (length < letters.Length && (OfCode(letters[..length]) is not null || Parcel.IsDevice(letters[..length]))) length++;
        return letters.Length == 0 ? null : new(letters[..Math.Min(length, letters.Length)], name);
    }

    /// <summary>Null for a code that is not in the table.</summary>
    internal static SetupTrack? OfCode(string code) => Table.FirstOrDefault(known => known.Codes.Contains(code, StringComparer.OrdinalIgnoreCase))?.Track;

    /// <summary>0 when the folder has the usual code of the track, more for its other codes, most for its name in words.</summary>
    internal static int PlaceOfCode(SetupTrack track, string folder) => Array.Find(Table, known => known.Track == track)?.Codes is { } codes && Array.FindIndex(codes, code => code.Equals(folder, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at ? at : int.MaxValue;

    /// <summary>The tracks that a name can mean, null when it names none.</summary>
    /// <param name="taken">Words that mean something else already. Those that name the track are added.</param>
    /// <param name="inSetups">The name of a setup: "Nurburgring" can be the Nordschleife there. The games call only one track like that.</param>
    /// <param name="shopCodes">The name is from a shop that writes tracks as codes.</param>
    internal static Found? Find(string[] words, bool[] taken, bool inSetups = false, bool shopCodes = false)
    {
        var all = new List<(Known Known, int From, int Until, int Letters, Word Word)>();
        for (var from = 0; from < words.Length; from++)
        {
            var together = "";
            for (var until = from; until < words.Length && until < from + MostTogether && !taken[until]; until++)
            {
                var before = together.Length;
                together += words[until];
                foreach (var known in Table)
                {
                    foreach (var word in known.Words)
                        if ((inSetups || !word.IsPerhaps) && word.Text.Length > before && together.StartsWith(word.Text, StringComparison.Ordinal) && MayFollow(word.Text, together[word.Text.Length..])) all.Add((known, from, until, word.Text.Length, word));
                    if (!shopCodes || until > from) continue;
                    foreach (var code in known.ShopCodes)
                        if (together.StartsWith(code.Text, StringComparison.Ordinal) && IsNumber(together.AsSpan(code.Text.Length), orNothing: true)) all.Add((known, from, until, code.Text.Length, code));
                }
            }
        }
        if (all.Count == 0) return null;
        // "Road Atlanta" is not Atlanta.
        all.RemoveAll(one => all.Exists(other => other.Known != one.Known && other.Letters > one.Letters && other.From <= one.From && other.Until >= one.Until));
        var isClear = all.Exists(one => one.Word is { GivesWay: false, IsPerhaps: false });
        // A code beside a clear name is something else: "R8 LMS" is a car.
        if (isClear) all.RemoveAll(one => one.Word.IsCode);
        foreach (var one in all) Array.Fill(taken, true, one.From, one.Until - one.From + 1);
        if (isClear) all.RemoveAll(one => one.Word.GivesWay);
        // Every place in the name leaves some tracks open. "PLM Atlanta": only one of them fits to both words.
        var open = all.Select(one => one.Known).Distinct().ToList();
        var fits = open.Where(known => all.GroupBy(one => (one.From, one.Until)).All(same => same.Any(one => one.Known == known))).ToList();
        return fits.Count == 0 ? new Found([.. open.Select(known => known.Track)], "") : new Found([.. fits.Select(known => known.Track)], string.Concat(words[all[0].From..(all[0].Until + 1)]));
    }

    /// <summary>It says something about the layout or the kind of place, and nothing about which one.</summary>
    internal static bool SaysLittle(string word) => Surroundings.Contains(word);

    /// <param name="Tracks">One = sure, several = ask.</param>
    /// <param name="Words">What named them, so that an answer can be remembered. Empty when the name speaks of different tracks.</param>
    internal sealed record Found(IReadOnlyList<SetupTrack> Tracks, string Words);

    /// <summary>"spa24h", "necw9".</summary>
    private static bool MayFollow(string word, string rest) => rest.Length == 0 || word.Length >= LongWord || Endings.Contains(rest) || IsNumber(rest.AsSpan().TrimStart('w').TrimEnd('h'), orNothing: false);

    private static bool IsNumber(ReadOnlySpan<char> text, bool orNothing) => text.Length > 0 ? !text.ContainsAnyExceptInRange('0', '9') : orNothing;

    private readonly record struct Word(string Text, bool GivesWay, bool IsPerhaps, bool IsCode);

    private sealed class Known(string[] line)
    {
        public string[] Codes { get; } = line[0].Split(' ');
        public Word[] Words { get; } = [.. line[2].Split(' ').Select(word => new Word(word.TrimEnd('~', '?'), word.EndsWith('~'), word.EndsWith('?'), IsCode: false))];
        public Word[] ShopCodes { get; } = line.Length > 3 ? [.. line[3].Split(' ').Select(code => new Word(code, GivesWay: true, IsPerhaps: false, IsCode: true))] : [];
        public SetupTrack Track => field ??= new SetupTrack(Codes[0], line[1]);
    }
}
