namespace Wsr.Engineer.Handbook;

/// <summary>
/// What a race engineer knows about cars, setups and driving, and how he works: Handbook.md, built into the program and part of the rules of every talk. A model knows most of it from
/// somewhere, but not which of two answers is right in a simulator, and not in which order to think.
/// </summary>
internal static class EngineerHandbook
{
    /// <summary>As the brain gets it. The same in every talk, so that the services can keep it.</summary>
    public static string Text { get; } = Read();

    private static string Read()
    {
        using var file = new StreamReader(typeof(EngineerHandbook).Assembly.GetManifestResourceStream("Handbook.md")!);
        return file.ReadToEnd().ReplaceLineEndings("\n").Trim();
    }
}
