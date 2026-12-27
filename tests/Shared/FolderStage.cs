using Wsr.Core.Ui.Pages;

namespace Wsr.Tests;

/// <summary>The folders of the app in whatever state a test or a picture wants to see.</summary>
internal sealed class StandInFolders : IFolderDesk
{
    public List<string> Asked { get; } = [];
    public string Home { get; set; } = @"C:\data\wesimracers";
    public bool CanMove { get; set; } = true;
    public IReadOnlyList<FilePlace> Places { get; set; } =
    [
        new("Settings", "settings.json: overlays, buttons, voices and every switch.", @"C:\data\wesimracers"),
        new("Keys and sign-ins", "credentials.json. Windows opens it only in your account on this PC.", @"C:\data\wesimracers"),
        new("Race summaries", "One small file for each race.", @"C:\data\wesimracers\races_summary"),
    ];
    public string MovesTo { get; set; } = "";
    public bool WaitsForStart { get; set; }
    public (long Done, long All) Copied { get; set; }
    public string Note { get; set; } = "";
    public string Trouble { get; set; } = "";
    public (string Folder, long Bytes) Before { get; set; } = ("", 0);

    public string MoveTo(string folder)
    {
        Asked.Add($"move to {folder}");
        if (Trouble.Length == 0) MovesTo = folder;
        return Trouble;
    }

    public void Stay()
    {
        Asked.Add("stay");
        (MovesTo, WaitsForStart) = ("", false);
    }

    public void DeleteBefore()
    {
        Asked.Add("delete the old files");
        Before = ("", 0);
    }
}
