namespace Wsr.Core.Overlays;

/// <summary>Every overlay of the app, in the order of the settings screen.</summary>
public static class AllOverlays
{
    public static IReadOnlyList<Overlay> Create() =>
    [
        new RelativeOverlay(),
        new StrategyOverlay(),
        new MapOverlay(),
        new StandingsOverlay(),
        new FuelOverlay(),
        new InfoOverlay(),
        new WeatherOverlay(),
        new SectorsOverlay(),
        new TyresOverlay(),
        new RpmOverlay(),
        new EngineerOverlay(),
        new NowOverlay(),
        new AlertsOverlay(),
        new RadarOverlay(),
        new RpmOverlay(),
        new DeltaOverlay(),
        new InputsOverlay(),
        new WindOverlay(),
        new ChatOverlay(),
        new HeartOverlay(),
    ];
}
