using Wsr.Core.Model;

namespace Wsr.Core.Settings;

/// <summary>When something switches on by itself. Every part left empty means "any"; all empty = only by hand.</summary>
public sealed class UseWhen
{
    public Sim Game;
    public List<SessionKind> Sessions = [];
    /// <summary>Car paths or class codes.</summary>
    public List<string> Cars = [];

    /// <summary>0 = does not fit. The highest number wins: car before session before game.</summary>
    public int Fit(Sim game, SessionKind session, string carPath, string classCode)
    {
        if ((Game != Sim.None && Game != game) || (Sessions.Count > 0 && !Sessions.Contains(session)) || (Cars.Count > 0 && !Cars.Contains(carPath) && !Cars.Contains(classCode))) return 0;
        return (Cars.Count > 0 ? 4 : 0) + (Sessions.Count > 0 ? 2 : 0) + (Game != Sim.None ? 1 : 0);
    }
}

/// <summary>A variation of the normal layout. It holds only the overlays that differ; all others come from <see cref="AppSettings.Overlays"/>.</summary>
public sealed class LayoutSettings
{
    public string Name = "";
    public UseWhen When = new();
    public Dictionary<string, OverlaySettings> Overlays = [];
    /// <summary>Where they are in every game, by overlay id. What is missing, as in a game that came later, stands where it stands in <see cref="Overlays"/>.</summary>
    public Dictionary<Sim, Dictionary<string, OverlayPlace>> Places = [];

    /// <summary>The overlay is as in the normal layout again.</summary>
    public void Forget(string overlay)
    {
        Overlays.Remove(overlay);
        foreach (var places in Places.Values) places.Remove(overlay);
    }
}

/// <summary>A picture for somebody else (viewers, a phone) with its own overlays, columns and look. Nothing here changes what the driver sees.</summary>
public sealed class OutputSettings
{
    public bool On;
    public LookSettings Look = new();
    /// <summary>By overlay id. X, Y and Anchor are not used: every overlay has its own address and OBS places it.</summary>
    public Dictionary<string, OverlaySettings> Overlays = [];
}
