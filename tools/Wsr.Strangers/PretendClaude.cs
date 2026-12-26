namespace Wsr.Strangers;

/// <summary>
/// Plays Claude Code for tests: it says its version, and otherwise does what stands in "claude.txt" beside it, one step in each line. What it was started with and what it got to read
/// it writes into "got.txt".
/// Steps: say (a line of its report) | write (a file) (a text) | wait (seconds) | child (seconds: a program that it leaves behind) | end (a code)
/// </summary>
internal static class PretendClaude
{
    public static int Run(string[] args)
    {
        var home = AppContext.BaseDirectory;
        if (args is ["--version"])
        {
            Console.WriteLine(File.Exists(Path.Combine(home, "version.txt")) ? File.ReadAllText(Path.Combine(home, "version.txt")) : "2.1.358 (Claude Code)");
            return 0;
        }
        using var input = new StreamReader(Console.OpenStandardInput());
        File.WriteAllText(Path.Combine(home, "got.txt"), $"{Environment.CurrentDirectory}\n{Environment.GetEnvironmentVariable("CLAUDECODE")}\n{string.Join('\n', args)}\n\n{input.ReadToEnd()}");
        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        foreach (var step in File.ReadLines(Path.Combine(home, "claude.txt")))
        {
            var (what, rest) = step.Split(' ', 2) is [var first, var second] ? (first, second) : (step, "");
            switch (what)
            {
                case "say": output.WriteLine(rest); break;
                case "write":
                    var place = Path.GetFullPath(rest[..rest.IndexOf(' ')]);
                    Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                    File.WriteAllText(place, rest[(rest.IndexOf(' ') + 1)..]);
                    break;
                case "wait": Thread.Sleep(int.Parse(rest) * 1000); break;
                case "child": System.Diagnostics.Process.Start(Environment.ProcessPath!, ["nap", rest]); break;
                case "end": return int.Parse(rest);
            }
        }
        return 0;
    }
}
