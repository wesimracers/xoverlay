using Wsr.Core.Demo;

namespace Wsr.Core.Tests;

/// <summary>Tracks so short that a test has driven a race in a moment.</summary>
internal static class SmallTracks
{
    public static DemoTrack SmallPark(float metres) => new("Small Park", metres, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45));

    public static DemoTrack LittlePark() => new("Little Park", 1500, new Bend(0.15f, 110, -45), new Bend(0.45f, 90, 60), new Bend(0.7f, 130, -55));
}
