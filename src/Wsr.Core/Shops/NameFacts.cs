using System.Collections.Frozen;
using System.Globalization;

namespace Wsr.Core.Shops;

/// <summary>
/// Everything that the name of a setup, or of a folder around it, tells. Every shop builds its names in its own way, and one
/// letter means different things: E is endurance at Coach Dave and "Esport" at GO Setups. So a single letter is only read when
/// the shop is known; Q and R mean the same everywhere.
/// </summary>
internal sealed record NameFacts
{
    private static readonly IReadOnlyDictionary<string, string> NoCars = new Dictionary<string, string>();

    /// <summary>Races for which shops make setups. Each is on another track every week.</summary>
    private static readonly FrozenSet<string> Races = "imsa gts gt3s gt3e gtsprint gtendurance pesc impc pcc britcar creventic dtm vrse".Split(' ').ToFrozenSet();

    /// <summary>What else shops write beside car and track, for example how a setup feels. It says nothing about where a file belongs.</summary>
    private static readonly FrozenSet<string> Harmless = ("season series fxd open final alt alternative bis caw qv rt hdf ldf highdownforce lowdownforce hybrid " +
        "looser tighter loose tight balanced stable aggressive consistent sprint pro lmgt3 hyp lap race setup setups iracing lmu new driver a b c d x and the for").Split(' ').ToFrozenSet();

    /// <summary>Longer ones first.</summary>
    private static readonly (string Word, SetupKind Kind)[] Kinds =
    [
        ("qualification", SetupKind.Qualifying), ("qualifying", SetupKind.Qualifying), ("qualify", SetupKind.Qualifying), ("quali", SetupKind.Qualifying), ("qualy", SetupKind.Qualifying), ("qual", SetupKind.Qualifying), ("endurance", SetupKind.Endurance),
        ("enduro", SetupKind.Endurance), ("endu", SetupKind.Endurance), ("race", SetupKind.Race), ("q", SetupKind.Qualifying), ("r", SetupKind.Race),
    ];

    /// <summary>Id of the shop, empty when unknown.</summary>
    public string Shop { get; private init; } = "";
    public SetupName Setup { get; private init; } = new();
    /// <summary>The tracks it can mean. One = sure.</summary>
    public IReadOnlyList<SetupTrack> Tracks { get; private init; } = [];
    /// <summary>The cars it can mean, by their folders. One = sure.</summary>
    public IReadOnlyList<string> Cars { get; private init; } = [];
    /// <summary>The words that name them, "992 cup". Empty when none do, and when the name speaks of different tracks.</summary>
    public string TrackWords { get; private init; } = "";
    public string CarWords { get; private init; } = "";
    /// <summary>Words nobody knows: one of them may be the car or the track.</summary>
    public IReadOnlyList<string> Unknown { get; private init; } = [];
    /// <summary>These and the races it speaks of, "dtm".</summary>
    public IReadOnlyList<string> Beside { get; private init; } = [];

    /// <param name="name">Without the ending of the file.</param>
    /// <param name="shop">When it is known from elsewhere.</param>
    /// <param name="learned">Cars that are not in our table, folder and name.</param>
    /// <param name="isUsed">The driver has setups of this car.</param>
    /// <param name="downloaded">For a season and a week in the name.</param>
    public static NameFacts Of(string name, string shop = "", IReadOnlyDictionary<string, string>? learned = null, Func<string, bool>? isUsed = null, DateOnly? downloaded = null)
    {
        var words = NameWords.Of(name);
        if (words.Length == 0) return new NameFacts { Shop = shop };
        if (OwnWay(words) is { } own) return new NameFacts { Shop = shop, Setup = own };
        var taken = new bool[words.Length];
        var named = SetupShops.In(words, taken);
        if (shop.Length == 0) shop = named;
        var (year, season, week) = ReadSeason(words, taken, shop);
        // Coach Dave's own names begin with the season and end with a letter and two digits: "24S4 IMSA M4GT3 RBR E01".
        if (shop.Length == 0 && taken[0] && season > 0 && Array.Exists(words, word => word.TrimStart('w') is ['e' or 'q' or 's', '0', >= '1' and <= '9'])) shop = "cda";
        var tracks = SetupTracks.Find(words, taken, inSetups: true, shopCodes: shop is "cda" or "go");
        var cars = SetupCars.Find(words, taken, learned ?? NoCars, isUsed ?? (_ => false));
        var setup = new SetupName { Week = downloaded is { } day ? RaceWeek.Of(year, season, week, day) : null, Version = year > 0 && season > 0 ? RaceWeek.VersionOf(year, season) : "" };
        for (var i = 0; i < words.Length; i++)
            if (!taken[i] && !(i > 0 && words[i - 1] is "no" or "not" or "non") && Read(words[i], shop, setup) is { } more) (setup, taken[i]) = (more, true);
        // Also the name of a series, so it counts only when nothing else tells more.
        if (setup.Kind == SetupKind.Unknown && words.Contains("sprint")) setup = setup with { Kind = SetupKind.Race };
        string[] unknown = [.. words.Where((word, i) => !taken[i] && !SaysLittle(word)).Distinct()];
        return new NameFacts
        {
            Shop = shop, Setup = setup, Tracks = tracks?.Tracks ?? [], TrackWords = tracks?.Words ?? "", Cars = cars?.Folders ?? [], CarWords = cars?.Words ?? "",
            Unknown = unknown, Beside = [.. words.Where(Races.Contains), .. unknown],
        };
    }

    /// <summary>Not the name of a car or a track, whatever else it is: a number, "s02", "1000km", the name of a series.</summary>
    private static bool SaysLittle(string word) =>
        word.Length < 2 || Races.Contains(word) || Harmless.Contains(word) || SetupTracks.SaysLittle(word) || word.AsSpan(1).ContainsOnlyDigits() || (char.IsAsciiDigit(word[0]) && word.TrimStart("0123456789") is "km" or "h" or "min" or "th" or "nd" or "rd" or "st");

    /// <summary>The driver's own way: Q, QW, R_S, RW_FULL, E_261215_F66_PARTLY_CLOUD_H56_S7, with W for wet and S for safe. Only when the whole name is built like this.</summary>
    private static SetupName? OwnWay(string[] words)
    {
        var first = words[0];
        if (first[0] is not ('q' or 'r' or 'e')) return null;
        var (at, isWet, isSafe) = (1, false, false);
        if (at < first.Length && first[at] == 'w') (isWet, at) = (true, at + 1);
        if (at < first.Length && first[at] == 's') (isSafe, at) = (true, at + 1);
        var number = first[at..];
        if (number.Length > 2 || (number.Length > 0 && !number.AsSpan().ContainsOnlyDigits())) return null;
        var next = 1;
        if (next < words.Length && words[next] == "s") (isSafe, next) = (true, next + 1);
        var setup = new SetupName { Kind = first[0] switch { 'q' => SetupKind.Qualifying, 'r' => SetupKind.Race, _ => SetupKind.Endurance }, Wet = isWet, Safe = isSafe, Number = number.Length > 0 ? int.Parse(number) : 1 };
        if (next == words.Length) return setup;
        if (words[next].Length != 6 || !DateOnly.TryParseExact($"20{words[next]}", "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            // Not "E_R1": somebody who names a second kind means something else by the E.
            foreach (var word in words.AsSpan(next))
                if (Read(word, "", new SetupName()) is not { Kind: SetupKind.Unknown }) return null;
                else setup = Read(word, "", setup)!;
            return setup;
        }
        var weather = SetupWeather.Of(words.AsSpan(next + 1));
        // Whoever writes down the weather would say so when it was made for a wet track. And a date that is no Tuesday was put there for another reason.
        setup = setup with { Dry = !isWet && weather is not null, Weather = weather };
        if (day.DayOfWeek == DayOfWeek.Tuesday) setup = setup with { Week = day, Version = $"{day.Year}.{day.Month:00}" };
        var kind = setup.Kind;
        foreach (var word in words.AsSpan(next + 1)) setup = Read(word, "", setup) ?? setup;
        // Behind it can stand what the shop has called it: "_R1_FULL_SAFE".
        return setup with { Kind = kind };
    }

    /// <summary>"26S4MS", "26S3W12", "2026 S4 W4", "S4" at Coach Dave and "263" at VRS. Zeros when there is none.</summary>
    private static (int Year, int Season, int Week) ReadSeason(string[] words, bool[] taken, string shop)
    {
        var (year, season, week) = (0, 0, 0);
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            var long4 = word.StartsWith("20", StringComparison.Ordinal) && word.Length >= 4 ? word[2..] : word;
            if (season == 0 && long4 is [>= '1' and <= '9', >= '0' and <= '9', 's', >= '1' and <= '4', ..] && (long4[4..].All(char.IsAsciiLetter) || long4[4] == 'w'))
            {
                (year, season, taken[i]) = (2000 + int.Parse(long4[..2]), long4[3] - '0', true);
                if (long4.Length > 5 && long4[4] == 'w') _ = int.TryParse(long4[5..], out week);
            }
            else if (season == 0 && word is ['s', >= '1' and <= '4'] && (i == 0 || words[i - 1] is [_, _] or ['2', '0', _, _] || shop == "cda"))
            {
                season = word[1] - '0';
                taken[i] = true;
                if (i > 0 && int.TryParse(words[i - 1], out var before)) (year, taken[i - 1]) = (before < 100 ? 2000 + before : before, true);
            }
            else if (season == 0 && shop == "vrs" && i > 0 && words[i - 1] == "vrs" && word is ['2', _, >= '1' and <= '4'] && int.TryParse(word, out var together)) (year, season, taken[i]) = (2000 + (together / 10), together % 10, true);
            else if (week == 0 && WeekIn(word) is > 0 and var number) (week, taken[i]) = (number, true);
            else if (week == 0 && word == "week" && i + 1 < words.Length && int.TryParse(words[i + 1], out number)) (week, taken[i], taken[i + 1], i) = (number, true, true, i + 1);
            // Behind the bare season VRS writes who made it: "VRS_263_JA_296GT3".
            else if (shop == "vrs" && i > 0 && season > 0 && taken[i - 1] && char.IsAsciiDigit(words[i - 1][^1]) && word.Length is 2 or 3 && word.All(char.IsAsciiLetter) && !SetupCars.IsWord(word) && SetupTracks.In(word) is null) taken[i] = true;
        }
        return (year, season, week);
    }

    /// <summary>"w12", "wk3", "week07": never a wet setup. 0 when it is none.</summary>
    private static int WeekIn(string word) =>
        Array.Find(["week", "wk", "w"], start => word.StartsWith(start, StringComparison.Ordinal)) is { } known && word.Length - known.Length is 1 or 2 && int.TryParse(word.AsSpan(known.Length), out var week) ? week : 0;

    /// <summary>What one word says about the setup. Null when it says nothing.</summary>
    private static SetupName? Read(string word, string shop, SetupName setup)
    {
        switch (word)
        {
            case "fixed" or "fxd": return setup with { Fixed = true };
            case "full": return setup with { FullTank = true };
            case "1lap" or "1l" or "onelap": return setup with { OneLap = true };
            case "esport" or "esports": return setup with { Fast = true };
            case "rain": return setup with { Wet = true };
            case "e" when shop == "go": return setup with { Fast = true };
            case "s" when shop == "go": return setup with { Safe = true };
            case "w" when shop == "go": return setup with { Wet = true };
        }
        if (word.StartsWith("bop", StringComparison.Ordinal) && word.AsSpan(3).ContainsOnlyDigits()) return setup with { Bop = true };
        if (word.Length is 2 or 3 or 4 && word[^1] == 'l' && int.TryParse(word[..^1], out var litres) && litres >= 5) return setup with { Litres = litres };
        if (shop == "hymo" && word is ['c' or 'w' or 'e', 'q' or 'r']) return setup with { Kind = word[1] == 'q' ? SetupKind.Qualifying : SetupKind.Race, Safe = word[0] == 'c', Wet = word[0] == 'w', Fast = word[0] == 'e' };
        if (shop == "cda" && word.TrimStart('w') is ['e' or 'q' or 's', ..] dave && (dave[1..] is "c" || (dave.Length == 3 && dave.AsSpan(1).ContainsOnlyDigits())))
            return setup with { Kind = dave[0] switch { 'q' => SetupKind.Qualifying, 's' => SetupKind.Race, _ => SetupKind.Endurance }, Wet = word[0] == 'w', Safe = dave[1..] == "c", Number = int.TryParse(dave[1..], out var version) ? version : 1 };
        var (kind, rest) = (setup.Kind, word);
        if (Array.Find(Kinds, one => word.StartsWith(one.Word, StringComparison.Ordinal)) is { Word: { } start } known) (kind, rest) = (known.Kind, word[start.Length..]);
        // P1Doks, Sim Racing Setups and VRS call endurance E; "Esafe" is clear everywhere.
        // else if (word[0] == 'e' && (shop is "p1doks" or "srs" || word.AsSpan(1) is "safe" or "wet")) (kind, rest) = (SetupKind.Endurance, word[1..]);  // 261226-174142 CLA
        else if (word[0] == 'e' && (shop is "p1doks" or "srs" or "vrs" || word.AsSpan(1) is "safe" or "wet")) (kind, rest) = (SetupKind.Endurance, word[1..]);  // 261226-174142 CLA
        var (isSafe, isWet, isDry) = (setup.Safe, setup.Wet, setup.Dry);
        for (var before = ""; before != rest;)
        {
            before = rest;
            if (rest.StartsWith("safe", StringComparison.Ordinal)) (isSafe, rest) = (true, rest[4..]);
            else if (rest.StartsWith("wet", StringComparison.Ordinal)) (isWet, rest) = (true, rest[3..]);
            else if (rest.StartsWith("dry", StringComparison.Ordinal)) (isDry, rest) = (true, rest[3..]);
        }
        rest = rest.TrimStart('v');
        // "Endu R02" is for a race of many hours, and "quali and race" for both, so it says nothing.
        if (setup.Kind == SetupKind.Endurance && kind == SetupKind.Race) kind = SetupKind.Endurance;
        else if ((setup.Kind, kind) is (SetupKind.Qualifying, SetupKind.Race) or (SetupKind.Race, SetupKind.Qualifying)) kind = SetupKind.Unknown;
        if (rest.Length == word.Length || rest.Length > 2 || !rest.AsSpan().ContainsOnlyDigits()) return null;
        return setup with { Kind = kind, Safe = isSafe, Wet = isWet, Dry = isDry, Number = rest.Length > 0 ? int.Parse(rest) : setup.Number };
    }
}

file static class Letters
{
    /// <summary>True for nothing at all, too.</summary>
    public static bool ContainsOnlyDigits(this ReadOnlySpan<char> text) => !text.ContainsAnyExceptInRange('0', '9');
}
