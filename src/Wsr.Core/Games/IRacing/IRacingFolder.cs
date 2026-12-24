namespace Wsr.Core.Games.IRacing;

/// <summary>Where iRacing keeps what belongs to this Windows user: Documents\iRacing. We only read there, except for telemetry files that we have asked for ourselves.</summary>
public static class IRacingFolder
{
    /// <summary>Windows says where the documents are, because OneDrive moves them. A test run puts its own folder here before anything else happens: it never looks into the documents of a person.</summary>
    public static string Place { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "iRacing");
}
