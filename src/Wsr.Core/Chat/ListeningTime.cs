using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Chat;

/// <summary>For how many seconds from now the driver can listen to something that is not about the race.</summary>
internal static class ListeningTime
{
    private const double StartOfRace = 90;
    private const float CloseCar = 1;

    /// <returns>Infinity when he does not drive or the track is neutralised, 0 when he needs his head: corners, fights, the start, the last lap.</returns>
    public static double Of(RaceState race)
    {
        var player = race.Frame.Player;
        if (!race.Live || !player.Driving || player.InReplay || player.InPitStall || race.Session.Neutralised) return double.PositiveInfinity;
        if (race.Session.Phase == SessionPhase.Formation || (race.Session.IsRace && race.Session.TimeGone < StartOfRace) || race.Finish.LastLap) return 0;
        if (race.Track.Busy || race.Traffic.Beside is not (SideBySide.Clear or SideBySide.Unknown) || (race.Frame.Flags & (TrackFlags.Yellow | TrackFlags.Blue)) != 0) return 0;
        if (IsClose(race.Relative.Ahead) || IsClose(race.Relative.Behind)) return 0;
        // It ends a moment before he brakes. Unknown until the track is learned: better silent than in a braking zone.
        return race.Track.NextQuiet(0) is { StartsIn: 0 } now ? now.Seconds : 0;
    }

    private static bool IsClose(ReadOnlySpan<RelativeRow> cars) => cars.Length > 0 && Math.Abs(cars[0].Interval) < CloseCar;
}
