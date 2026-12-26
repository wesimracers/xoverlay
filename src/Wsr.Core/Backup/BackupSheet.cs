using System.Text;

namespace Wsr.Core.Backup;

/// <summary>
/// What he needs when this PC is gone, on one page to print or to put on his phone. The backup opens with nothing else, so it is the one thing that must not lie on this PC alone.
/// </summary>
public static class BackupSheet
{
    public const string FileName = "wesimracers - how to get my backup back.txt";
    private const string Client = "Google client:", Secret = "Google client secret:", Code = "Code for keys and sign-ins:";

    /// <param name="code">As it is written down. Empty = no keys go along.</param>
    /// <param name="client">Of his own Google project. Null = the app brings one along, or it is not needed.</param>
    public static string Write(string pc, string place, string code, (string Id, string Secret)? client)
    {
        var text = new StringBuilder();
        void Line(string line = "") => text.Append(line).Append("\r\n");
        Line("wesimracers: how to get your backup back");
        Line();
        Line("Keep this page away from this PC: print it, or put it on your phone. Whoever has it and your backup has your keys.");
        Line();
        Line($"This PC: {pc}");
        Line($"The backup: {place}");
        if (code.Length > 0) Line($"{Code} {code}");
        if (client is var (id, secret))
        {
            Line($"{Client} {id}");
            Line($"{Secret} {secret}");
        }
        Line();
        Line("On the new PC:");
        Line("1. Install your games and programs, start each of them once and close them again.");
        Line("2. Start wesimracers. At its first start choose \"I have a backup\", later the page Backup.");
        Line($"3. {(client is null ? "Choose the same place as above." : "Choose Google Drive, and then this file.")}");
        Line("4. Choose this PC in the list, look at what would change, and bring it back.");
        if (code.Length > 0) Line("5. Type in the code above. It opens your keys and sign-ins.");
        return text.ToString();
    }

    /// <summary>The Google client that stands on the page. Null when there is none.</summary>
    public static (string Id, string Secret)? ClientIn(string text)
    {
        var (id, secret) = (After(text, Client), After(text, Secret));
        return id.Length > 0 && secret.Length > 0 ? (id, secret) : null;
    }

    private static string After(string text, string title) => text.Split('\n').Select(static line => line.Trim()).FirstOrDefault(line => line.StartsWith(title, StringComparison.Ordinal))?[title.Length..].Trim() ?? "";
}
