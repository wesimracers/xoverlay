using System.Net;

namespace Wsr.Core.Manuals;

/// <summary>iRacing's page with all manuals: which PDF belongs to which car.</summary>
internal static class ManualPage
{
    public const string Address = "https://www.iracing.com/resources/user-manuals/";

    /// <summary>Address and caption of every PDF on the page. Only iRacing's own servers count, whatever stands there.</summary>
    public static Dictionary<string, string> Links(string html)
    {
        var links = new Dictionary<string, string>();
        const string start = "href=\"";
        for (var at = html.IndexOf(start, StringComparison.Ordinal); at >= 0;)
        {
            at += start.Length;
            var end = html.IndexOf('"', at);
            if (end < 0) break;
            var next = html.IndexOf(start, end, StringComparison.Ordinal);
            var address = WebUtility.HtmlDecode(html[at..end]);
            // The picture and the button below it lead to the same file, but only one of them has a caption.
            if (IsManual(address) && links.GetValueOrDefault(address, "").Length == 0) links[address] = Caption(html[end..(next < 0 ? html.Length : next)]);
            at = next;
        }
        return links;
    }

    /// <summary>Empty when there is no manual for the car.</summary>
    /// <param name="known">The address in our car facts, perhaps of an older version. Empty when we know none.</param>
    /// <param name="names">What the car is called, by us and by the game.</param>
    public static string For(IReadOnlyDictionary<string, string> links, string known, params ReadOnlySpan<string> names)
    {
        // The name of the file stays the same, only its version and its month move on. An address the user has chosen stays as it is.
        if (known.Length > 0) return !IsManual(known) ? known : links.Keys.Where(address => Stem(address) == Stem(known)).Order(StringComparer.Ordinal).LastOrDefault() ?? known;
        foreach (var name in names)
        {
            // "Aston Martin Valkyrie" finds "Aston Martin Valkyrie AMR-LMH". Never the other way round: a car with "Evo" behind its name is another car.
            var asked = Words(name);
            var found = links.Where(link => asked.IsSubsetOf(Words(link.Value))).OrderBy(link => link.Value.Length).ThenByDescending(link => link.Key, StringComparer.Ordinal).FirstOrDefault().Key;
            if (asked.Count > 1 && found is not null) return found;
        }
        return "";
    }

    public static bool IsManual(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.EndsWith(".iracing.com", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    private static string Caption(string html)
    {
        var start = html.IndexOf("<figcaption", StringComparison.Ordinal);
        var (from, to) = start < 0 ? (-1, -1) : (html.IndexOf('>', start) + 1, html.IndexOf("</figcaption>", start, StringComparison.Ordinal));
        return from > 0 && to > from ? WebUtility.HtmlDecode(html[from..to]).Trim() : "";
    }

    /// <summary>".../2025/01/Acura-ARX-06-GTP-V2.pdf" and ".../2026/09/UM-Acura-ARX-06-GTP-Manual_V3.pdf" are the same manual.</summary>
    private static string Stem(string address)
    {
        var name = Path.GetFileNameWithoutExtension(address).ToLowerInvariant();
        return string.Join(' ', name.Split('-', '_', ' ', '.').Where(part => part is not ("um" or "manual" or "") && !IsVersion(part)));

        static bool IsVersion(string part) => part[0] == 'v' && part.Length < 4 && part.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    private static HashSet<string> Words(string name) => [.. name.ToLowerInvariant().Split([' ', '-', '_', '(', ')', '.', '<', '>'], StringSplitOptions.RemoveEmptyEntries)];
}
