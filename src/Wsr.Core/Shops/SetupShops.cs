namespace Wsr.Core.Shops;

/// <summary>Somebody who offers setups.</summary>
/// <param name="Id">For our files.</param>
/// <param name="Page">Where its setups of the week can be found.</param>
/// <param name="Program">What it says about a program of its own: "GO Fast, its own program, puts your setups in place". Empty when it has none.</param>
/// <param name="ForbidsRobots">Its terms forbid programs that fetch by themselves, unless the shop has allowed it in writing.</param>
public sealed record SetupShop(string Id, string Name, string Page, string Program, bool ForbidsRobots);

/// <summary>The shops we know. The facts are in setup-shops.txt.</summary>
public static class SetupShops
{
    private static readonly (SetupShop Shop, string[] Words, string[] Sites)[] Table =
        [.. NameWords.Table("setup-shops.txt").Select(line => (new SetupShop(line[0], line[1], line[4], line[5], line[6].Length > 0), line[2].Split(' ', StringSplitOptions.RemoveEmptyEntries), line[3].Split(' ')))];

    public static IReadOnlyList<SetupShop> All { get; } = [.. Table.Select(one => one.Shop)];

    public static SetupShop? ById(string id) => All.FirstOrDefault(shop => shop.Id == id);

    /// <summary>"VRS" for "vrs", empty for a shop that is not in the table.</summary>
    public static string NameOf(string id) => ById(id)?.Name ?? "";

    /// <summary>A shop is called like this.</summary>
    internal static bool IsName(string word) => Array.Exists(Table, one => one.Shop.Id.Equals(word, StringComparison.OrdinalIgnoreCase) || one.Words.Contains(word.ToLowerInvariant()) || one.Words.Contains($"^{word.ToLowerInvariant()}"));

    /// <summary>The shop that stands in the name of a file, by its id. Empty when none does.</summary>
    /// <param name="taken">The word that names it is added.</param>
    internal static string In(string[] words, bool[] taken)
    {
        for (var i = 0; i < words.Length; i++)
            foreach (var (shop, marks, _) in Table)
                foreach (var mark in marks)
                {
                    if ((mark[0] == '^' && i > 0) || !(mark[^1] == '#' ? words[i].TrimEnd("0123456789").SequenceEqual(mark.AsSpan().Trim("^#")) && char.IsAsciiDigit(words[i][^1]) : words[i] == mark.TrimStart('^'))) continue;
                    taken[i] = true;
                    return shop.Id;
                }
        return "";
    }

    /// <summary>
    /// Windows notes beside a file where it was downloaded ("Zone.Identifier"). Gives the shop it came from, or the zip it was
    /// taken out of. Only the name of the shop is ever kept: the addresses can hold keys.
    /// </summary>
    public static (string Shop, string Zip) OfMark(string mark)
    {
        var zip = "";
        // The page he was on says more than the machine that sent the file.
        foreach (var kind in (string[])["ReferrerUrl=", "HostUrl="])
            foreach (var line in mark.Split('\n'))
            {
                if (!line.StartsWith(kind, StringComparison.OrdinalIgnoreCase)) continue;
                var place = line[kind.Length..].Trim();
                // Never one on another machine: only asking there would hand over his Windows login.
                if (Parcel.IsZip(place) && Path.IsPathFullyQualified(place) && place[1] is not ('/' or '\\' or '?')) zip = place;
                else if (Uri.TryCreate(place, UriKind.Absolute, out var address) && OfSite(address.Host) is { Length: > 0 } shop) return (shop, "");
            }
        return ("", zip);
    }

    /// <summary>The shop with this web page, empty when we do not know it.</summary>
    public static string OfAddress(string address) => Uri.TryCreate(address, UriKind.Absolute, out var page) ? OfSite(page.Host) : "";

    private static string OfSite(string host) => Table.FirstOrDefault(one => Array.Exists(one.Sites, site => host.Equals(site, StringComparison.OrdinalIgnoreCase) || host.EndsWith($".{site}", StringComparison.OrdinalIgnoreCase))).Shop?.Id ?? "";
}
