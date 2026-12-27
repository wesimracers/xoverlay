using System.Text;

namespace Wsr.Engineer.Workshop;

/// <summary>
/// What new code could do that the driver should know before it runs. It reads the code as a compiler does: without spaces and comments between two words, and a letter that is
/// written as a number is that letter. It is a look at the words and no proof: what is found is told, and most of what a change could do in secret goes through one of these.
/// </summary>
internal static class CodePowers
{
    /// <summary>Whole words of the code, and what they mean to him.</summary>
    private static readonly (string[] Words, string Means)[] All =
    [
        (["Process", "ProcessStartInfo", "StartInfo", "ShellExecute", "CreateProcess", "OpenLink", "OpenFile", "Launcher", "Launch", "IDesktop", "IAddOnRunner"], "starts other programs"),
        (["IWeb", "_web", "web", "WebCall", "WinHttpWeb", "ILiveSocket", "System.Net", "HttpClient", "HttpMessageInvoker", "SocketsHttpHandler", "HttpClientHandler", "HttpRequestMessage", "WebClient", "WebRequest", "Socket", "TcpClient", "TcpListener", "UdpClient", "Dns", "new Ping", "SmtpClient", "LocalServer", "://"], "talks to the internet"),
        (["File", "Directory", "FileInfo", "DirectoryInfo", "FileStream", "FileMode", "StreamWriter", "SafeFile", "ZipFile", "MemoryMappedFile", "XmlWriter", "XmlDocument", "XDocument", "XElement"], "writes, moves or deletes files"),
        (["SecretStore", "ISecretStore", "ICredentials", "EngineerLogins", "SharedLogins", "ProtectedData", "Crypt32", "secrets", "_secrets"], "reads your logins"),
        (["KeySender", "SendInput", "keybd_event", "mouse_event", "SendKeys", "TypeText", "SendReply", "CommandKind.Confirm", "IPitCommands", "IRacingPitCommands"], "presses keys, writes in your name or gives orders to the game"),
        // What is called by its name in a text could be anything of this as well.
        (["LibraryImport", "DllImport", "NativeLibrary", "Marshal", "unmanaged", "Com", "Registry", "RegistryKey", "SetEnvironmentVariable", "User32", "Kernel32", "Shell32", "Assembly", "AssemblyLoadContext", "AppDomain", "Activator", "Reflection",
            "GetMethod", "GetMethods", "GetConstructor", "GetConstructors", "InvokeMember", "DynamicInvoke"], "calls Windows directly"),
        (["SendNames", "BoughtSetupsAllowed", "BoughtAllowed", "MonthlyLimit", "SessionLimit", "WorkshopLimit", "StayConnected", "CheckForUpdates", "WarningAccepted"], "touches what only you decide: costs, names, bought setups, updates"),
    ];

    /// <summary>With these behind it a file is only looked at.</summary>
    private static readonly string[] OnlyLooks = [".Exists(", ".Read", ".OpenRead(", ".OpenText(", ".GetLastWriteTime", ".GetFiles(", ".GetDirectories(", ".GetFileSystemEntries(", ".Enumerate"];

    /// <param name="files">Each before and after the change.</param>
    public static IReadOnlyList<string> Of(IEnumerable<(string Before, string Now)> files)
    {
        var found = new HashSet<string>();
        foreach (var (before, now) in files)
        {
            var known = Count(before);
            foreach (var (what, count) in Count(now)) if (count > known.GetValueOrDefault(what)) found.Add(what.Means);
        }
        return [.. All.Select(static power => power.Means).Where(found.Contains)];
    }

    /// <summary>The statements that can do something of the kind, and how often each stands there: one more of the same is new as well.</summary>
    private static Dictionary<(string Means, string Statement), int> Count(string text)
    {
        var all = new Dictionary<(string, string), int>();
        // A comment in the middle of a line may hide the dot between two words, and a text may look like a comment that hides the code behind it. So both ways to read it count.
        foreach (var code in new[] { Tight(text), Tight(WithoutComments(text)) }.Distinct())
            foreach (var statement in code.Split([';', '{', '}'], StringSplitOptions.RemoveEmptyEntries))
                foreach (var (words, means) in All)
                    if (words.Any(word => Has(statement, word))) all[(means, statement)] = all.GetValueOrDefault((means, statement)) + 1;
        return all;
    }

    /// <summary>"using S = System.IO": from there on "S.File" looks like a name of ours.</summary>
    private static bool IsNewName(string code, string word)
    {
        if (code.IndexOf("using ", StringComparison.Ordinal) is not (>= 0 and var at) || code.IndexOf('=', at) is not (> 0 and var equals)) return false;
        var meant = code.AsSpan(equals + 1);
        if (meant.StartsWith("global::")) meant = meant["global::".Length..];
        return word == "Process" ? meant.SequenceEqual("System.Diagnostics") : meant.SequenceEqual("System.IO");
    }

    private static bool Has(string code, string word)
    {
        if (word is "File" or "Directory" or "Process" && IsNewName(code, word)) return true;
        for (var at = code.IndexOf(word, StringComparison.Ordinal); at >= 0; at = code.IndexOf(word, at + 1, StringComparison.Ordinal))
        {
            var end = at + word.Length;
            if (IsLetter(word[0]) && ((at > 0 && IsLetter(code[at - 1])) || (end < code.Length && IsLetter(code[end])))) continue;
            if (word is not ("File" or "Directory" or "Process")) return true;
            // "manual.File" is a name of ours, "System.IO.File" is not.
            if (at > 0 && code[at - 1] == '.' && !code.AsSpan(0, at).EndsWith("IO.") && !code.AsSpan(0, at).EndsWith("Diagnostics.")) continue;
            if (!OnlyLooks.Any(look => code.AsSpan(end).StartsWith(look, StringComparison.Ordinal))) return true;
        }
        return false;
    }

    /// <summary>One space between two words, none anywhere else, and no lines that are only a comment.</summary>
    private static string Tight(string text)
    {
        var tight = new StringBuilder(text.Length);
        foreach (var line in text.EnumerateLines())
        {
            // Unless a longer comment ends in it, and code begins.
            if (line.TrimStart().StartsWith("//") && !line.Contains("*/", StringComparison.Ordinal)) continue;
            var isApart = true;
            for (var i = 0; i < line.Length; i++)
            {
                if (char.IsWhiteSpace(line[i]))
                {
                    isApart = true;
                    continue;
                }
                var letter = Letter(line, ref i);
                if (isApart && tight.Length > 0 && IsLetter(letter) && IsLetter(tight[^1])) tight.Append(' ');
                tight.Append(letter);
                isApart = false;
            }
        }
        return tight.ToString();
    }

    /// <summary>"\u0065" is an "e", also in the middle of a name.</summary>
    private static char Letter(ReadOnlySpan<char> line, ref int at)
    {
        if (line[at] != '\\' || at + 1 >= line.Length || line[at + 1] is not ('u' or 'U')) return line[at];
        var digits = line[at + 1] == 'u' ? 4 : 8;
        if (at + 2 + digits > line.Length || !uint.TryParse(line.Slice(at + 2, digits), System.Globalization.NumberStyles.AllowHexSpecifier, null, out var code) || code > char.MaxValue) return line[at];
        at += 1 + digits;
        return (char)code;
    }

    private static string WithoutComments(string text)
    {
        var rest = new StringBuilder(text.Length);
        for (var from = 0; ;)
        {
            var at = text.IndexOf("/*", from, StringComparison.Ordinal);
            if (at < 0) return rest.Append(text, from, text.Length - from).ToString();
            rest.Append(text, from, at - from);
            var end = text.IndexOf("*/", at + 2, StringComparison.Ordinal);
            if (end < 0) return rest.ToString();
            from = end + 2;
        }
    }

    private static bool IsLetter(char letter) => char.IsLetterOrDigit(letter) || letter == '_';
}
