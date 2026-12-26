using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;

namespace Wsr.Core.Backup;

/// <summary>
/// Finds files in which somebody keeps a password or a key. For folders that our list does not know: those that the driver has added himself, and his scripts. One too many does no harm, it goes along all the same,
/// only locked. One too few would lie open on somebody else's server.
/// </summary>
public static partial class LoginSense
{
    /// <summary>Of a text that is read. Lists of settings are small, and what is larger is data.</summary>
    private const int MostBytes = 512 << 10, MostRemembered = 20_000;
    private static readonly string[] Names =
    [
        ".env", ".env.*", "*.env", "*secret*", "*password*", "*passwd*", "*passwort*", "*senha*", "*contrase*", "*credential*", "*token*", "*login*", "*cookie*", "*apikey*", "*api-key*", "*api_key*", "*.pem", "*.key", "*.pfx", "*.p12", "*.ppk",
        "*.kdbx", "*.ovpn", "id_rsa*", "id_ed25519*", ".npmrc", ".netrc", "_netrc",
    ];
    private static readonly HashSet<string> Folders = new(["private", "secrets", "credentials", ".ssh", ".aws", ".gnupg"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Texts = new(
        ["", ".txt", ".md", ".json", ".jsonc", ".ini", ".cfg", ".conf", ".config", ".properties", ".toml", ".yaml", ".yml", ".xml", ".csv", ".ps1", ".psm1", ".psd1", ".cmd", ".bat", ".vbs", ".js", ".mjs", ".ts", ".wsf", ".py", ".pyw", ".ahk", ".sh", ".reg", ".url", ".lua"],
        StringComparer.OrdinalIgnoreCase);
    /// <summary>What was read once is not read every day.</summary>
    private static readonly ConcurrentDictionary<string, (long Size, DateTime Written, bool IsLogin)> Known = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="path">Its parts below the folder, its name last.</param>
    public static bool IsLogin(FileInfo file, ReadOnlySpan<string> path)
    {
        foreach (var folder in path[..^1])
            if (Folders.Contains(folder)) return true;
        foreach (var name in Names)
            if (FileSystemName.MatchesSimpleExpression(name, path[^1])) return true;
        if (file.Length is 0 or > MostBytes || !Texts.Contains(file.Extension)) return false;
        if (Known.TryGetValue(file.FullName, out var known) && known.Size == file.Length && known.Written == file.LastWriteTimeUtc) return known.IsLogin;
        if (Known.Count > MostRemembered) Known.Clear();
        var isLogin = Holds(file.FullName);
        Known[file.FullName] = (file.Length, file.LastWriteTimeUtc, isLogin);
        return isLogin;
    }

    /// <summary>What cannot be read now is locked to be on the safe side.</summary>
    private static bool Holds(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return HoldsLogin(reader.ReadToEnd());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    public static bool HoldsLogin(string text)
    {
        try
        {
            return Said().IsMatch(text) || Shapes().IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
    }

    /// <summary>"password": "...", token = ..., api_key: ...</summary>
    [GeneratedRegex("""(?:pass(?:word|wd|phrase)?|pwd|senha|secret|token|api[_\-]?key|private[_\-]?key|authorization|bearer)["']?\s*(?::|=|=>)\s*["']?[^\s"'$%{}<>()\[\],;]{6,}""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 2000)]
    private static partial Regex Said();

    /// <summary>Keys that are known by their looks, a name and a password in an address, and addresses that are a key themselves.</summary>
    [GeneratedRegex("""sk-[A-Za-z0-9_\-]{16,}|gh[pousr]_[A-Za-z0-9]{20,}|AIza[0-9A-Za-z_\-]{30,}|xox[abprs]-[0-9A-Za-z\-]{10,}|eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}|-----BEGIN [A-Z ]*PRIVATE KEY|https?://[^/\s:@]+:[^/\s:@]+@|discord(?:app)?\.com/api/webhooks/|hooks\.slack\.com/services/""", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex Shapes();
}
