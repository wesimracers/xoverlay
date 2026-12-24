namespace Wsr.Core.Overlays;

/// <summary>Every overlay of the app, in the order of the settings screen.</summary>
public static class AllOverlays
{
    public static IReadOnlyList<Overlay> Create() =>
    [
        new RelativeOverlay(),
        new StrategyOverlay(),
        new MapOverlay(),
        new EngineerOverlay(),
        new RpmOverlay(),
        new ChatOverlay(),
        new HeartOverlay(),
    ];
}
