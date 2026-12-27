using Wsr.Core.Clips;

namespace Wsr.Tests;

/// <summary>The film of the last seconds in whatever state a test or a picture wants to see.</summary>
internal sealed class StandInClips : IClipDesk
{
    public ClipNow Now { get; set; } = new(ClipPhase.Waiting);
    public string Folder => @"C:\Users\Max\Videos\wesimracers";
    public (int Width, int Height) Size { get; set; } = (3440, 1440);
    public (int Width, int Height) Screen { get; set; } = (3440, 1440);
    public List<string> Asked { get; } = [];
    public void OpenFolder() => Asked.Add("folder");
    public void Play() => Asked.Add("play");
}
