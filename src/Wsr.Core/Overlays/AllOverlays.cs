namespace Wsr.Core.Overlays;

/// <summary>Every overlay of the app, in the order of the settings screen.</summary>
public static class AllOverlays
{
    public static IReadOnlyList<Overlay> Create() =>
    [
        new RelativeOverlay(),
        new StandingsOverlay(),
        new FuelOverlay(),
        new InfoOverlay(),
        new WeatherOverlay(),
        new SectorsOverlay(),
        new TyresOverlay(),
        new RpmOverlay(),
        new ChatOverlay(),
        new HeartOverlay(),
    ];
}
