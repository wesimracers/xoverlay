using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;

namespace Wsr.Core.Backup;

/// <summary>
/// Finds files in which somebody keeps a password or a key: in folders that our list does not know, and in tools into which a driver writes whatever he likes. One too many does no harm, it goes along all the same,
/// only locked. One too few would lie open on somebody else's server.
/// </summary>
public static partial class LoginSense
{
    /// <summary>Of a text that is read: what is larger is data. And of a file that counts by its name or its folder alone: with a film in "private" the locked package would be sent as a whole after every new login.</summary>
    private const int MostBytes = 2 << 20, LargestByName = 8 << 20, MostRemembered = 100_000;
    private static readonly string[] Names =
    [
        ".env", ".env.*", "*.env", "*secret*", "*password*", "*passwd*", "*passwort*", "*kennwort*", "*senha*", "*contrase*", "*credential*", "*token*", "*login*", "*cookie*", "*apikey*", "*api-key*", "*api_key*", "*.pem", "*.key", "*.pfx",
        "*.p12", "*.ppk", "*.kdbx", "*.ovpn", "id_rsa*", "id_ed25519*", ".npmrc", ".netrc", "_netrc",
    ];
    private static readonly HashSet<string> Folders = new(["private", "secrets", "credentials", ".ssh", ".aws", ".gnupg"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Texts = new(
        ["", ".txt", ".md", ".json", ".jsonc", ".ini", ".cfg", ".conf", ".config", ".settings", ".properties", ".toml", ".yaml", ".yml", ".xml", ".csv", ".ps1", ".psm1", ".psd1", ".cmd", ".bat", ".vbs", ".js", ".mjs", ".ts", ".wsf", ".py", ".pyw",
            ".ahk", ".sh", ".reg", ".url", ".lua", ".rdp", ".vnc", ".htm", ".html", ".php", ".sql", ".ino", ".h", ".hpp", ".c", ".cpp", ".cs", ".go", ".rb"],
        StringComparer.OrdinalIgnoreCase);
    /// <summary>What was read once is not read every day.</summary>
    private static readonly ConcurrentDictionary<string, (long Size, DateTime Written, bool IsLogin)> Known = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="path">Its parts below the folder, its name last.</param>
    /// <param name="isListed">It belongs to a program of our list. There only texts count: a picture called "token.png" belongs to a dash.</param>
    public static bool IsLogin(FileInfo file, ReadOnlySpan<string> path, bool isListed = false)
    {
        var isText = Texts.Contains(file.Extension);
        if (isListed && !isText) return false;
        if (file.Length <= LargestByName && IsCalledLikeOne(path)) return true;
        if (!isText || file.Length is 0 or > MostBytes) return false;
        if (Known.TryGetValue(file.FullName, out var known) && known.Size == file.Length && known.Written == file.LastWriteTimeUtc) return known.IsLogin;
        // What cannot be read now is locked to be on the safe side, and looked at again the next time.
        if (Holds(file.FullName) is not { } isLogin) return true;
        if (Known.Count > MostRemembered) Known.Clear();
        Known[file.FullName] = (file.Length, file.LastWriteTimeUtc, isLogin);
        return isLogin;
    }

    private static bool IsCalledLikeOne(ReadOnlySpan<string> path)
    {
        foreach (var folder in path[..^1])
            if (Folders.Contains(folder)) return true;
        foreach (var name in Names)
            if (FileSystemName.MatchesSimpleExpression(name, path[^1])) return true;
        return false;
    }

    /// <summary>Null when another program does not let go of it.</summary>
    private static bool? Holds(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return HoldsLogin(reader.ReadToEnd());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static bool HoldsLogin(string text)
    {
        try
        {
            return Said().IsMatch(text) || Tagged().IsMatch(text) || Handed().IsMatch(text) || Shapes().IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    private const string Words = """pass(?:word|wd|phrase|wort)|pwd|kennwort|senha|palavra-?passe|contrase[ñn]a|secret|token|api[_\- ]?key|private[_\-]?key|stream[_\- ]?key""";

    /// <summary>"password": "...", token = ..., api_key: ..., pw := "...". Not a variable: that one gets it from somewhere else.</summary>
    [GeneratedRegex($$"""(?:{{Words}}|(?<!by|com)pass|authorization|bearer)["']?\s*(?::=|=>|[:=])\s*(?:"(?![$%{<])[^"\r\n]{4,}"|'(?![$%{<])[^'\r\n]{4,}'|(?![$%{(\[<"'])[^\s"'<>,;()]{6,})""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 2000)]
    private static partial Regex Said();

    /// <summary>&lt;Password&gt;...&lt;/Password&gt;, and key="Password" value="...".</summary>
    [GeneratedRegex($$"""<(?:pass|[\w.:\-]*(?:{{Words}})[\w.\-]*)(?:\s[^<>]*)?>\s*(?![$%{]|\d+\s*<)[^<>\s][^<>]{4,}<|(?:key|name|id)\s*=\s*"[^"]*(?:{{Words}})[^"]*"\s+value\s*=\s*"(?![$%{])[^"]{4,}""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 2000)]
    private static partial Regex Tagged();

    /// <summary>Handed over on a command line: "-Password ...", "--token ...", "net use Z: \\nas\sim ...", "curl -u name:...".</summary>
    [GeneratedRegex($$"""(?<![\w\-])--?(?:{{Words}}|pass)[ \t]+["']?(?![$%{\-"'])[^\s"']{4,}|ConvertTo-SecureString[ \t]+(?:-String[ \t]+)?["'](?![$%{])[^"'\r\n]{4,}|\bnet[ \t]+use[ \t][^\r\n]*\\\\\S+[ \t]+(?![/*$%])\S{3,}|\bcurl\b[^\r\n]*[ \t](?:-u|--user)[ \t]+["']?[^\s:"'$%]+:(?![$%])[^\s"']{3,}""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 2000)]
    private static partial Regex Handed();

    /// <summary>Keys that are known by their looks, a name and a password in an address, addresses that are a key themselves, and our own page with the code.</summary>
    [GeneratedRegex("""sk-[A-Za-z0-9_\-]{16,}|gh[pousr]_[A-Za-z0-9]{20,}|AIza[0-9A-Za-z_\-]{30,}|xox[abprs]-[0-9A-Za-z\-]{10,}|eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}|-----BEGIN [A-Z ]*PRIVATE KEY|oauth:[a-z0-9]{20,}|live_[0-9]{5,}_[A-Za-z0-9]{8,}|password 51:b:[0-9A-Fa-f]{16,}|https?://[^/\s:@]+:[^/\s:@]+@|discord(?:app)?\.com/api/webhooks/|hooks\.slack\.com/services/|streamlabs\.com/(?:alert-box|widgets?)/[^\s"']*[A-Za-z0-9]{10,}|streamelements\.com/overlay/[0-9a-f]{10,}/[A-Za-z0-9_\-]{10,}|pulsoid\.net/widget/view/[0-9a-f\-]{20,}|Code for keys and sign-ins: \w{5}""", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex Shapes();
}
