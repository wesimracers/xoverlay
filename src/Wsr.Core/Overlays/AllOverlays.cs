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
        new SplitsOverlay(),
        new TyresOverlay(),
        new DamageOverlay(),
        new StrategyOverlay(),
        new MapOverlay(),
        new EngineerOverlay(),
        new NowOverlay(),
        new AlertsOverlay(),
        new RadarOverlay(),
        new DashboardOverlay(),
        new RpmOverlay(),
        new DeltaOverlay(),
        new InputsOverlay(),
        new WindOverlay(),
        new ChatOverlay(),
        new HeartOverlay(),
    ];
}
