using Wsr.Core.Model;

namespace Wsr.Lab;

/// <summary>
/// The recordings of the old app as a game would send them: ten readings per second in place of two, cars moved evenly in between, and the
/// player's pedals worked out from his speed. Good enough to find the places where he brakes.
/// </summary>
internal sealed class SmoothTape(string[] files, double seconds)
{
    private const int Pieces = 5;
    private float _fastest = 60, _side = 1;
    private bool _turns;

    /// <param name="each">Gets the same frame every time.</param>
    public void Play(Action<Frame, RaceInfo> each)
    {
        var (before, next, frame) = (new Frame(), new Frame(), new Frame());
        var (known, until) = (false, double.PositiveInfinity);
        var info = RaceInfo.Empty;
        foreach (var file in files)
            foreach (var (read, facts) in new OldRecording(file).Read())
            {
                if (known && facts.Track.Key != info.Track.Key && info.Track.Key.Length > 0) return;
                Copy(read, next);
                if (double.IsInfinity(until) && next.Phase == SessionPhase.Racing) until = next.SessionTime + seconds;
                if (next.SessionTime > until) return;
                var passed = next.SessionTime - before.SessionTime;
                if (known && passed is > 0.1 and < 2)
                    for (var i = 1; i <= Pieces; i++)
                    {
                        Copy(i == Pieces ? next : before, frame);
                        Between(before, next, frame, i / (float)Pieces, passed);
                        for (var n = 0; i == Pieces && n < read.ReportCount; n++) frame.Report(read.Reports[n]);
                        each(frame, facts);
                    }
                Copy(next, before);
                (known, info) = (true, facts);
            }
    }

    private void Between(Frame before, Frame next, Frame frame, float share, double passed)
    {
        frame.SessionTime = frame.Clock = before.SessionTime + (passed * share);
        for (var car = 0; car < frame.CarCount; car++)
        {
            ref readonly var from = ref before.Cars[car];
            ref readonly var to = ref next.Cars[car];
            ref var now = ref frame.Cars[car];
            now.SeenAt = frame.SessionTime;
            if (!from.InWorld || !to.InWorld) continue;
            var way = to.LapFraction - from.LapFraction;
            if (way < -0.5f) way += 1;
            if (way is < 0 or > 0.1f) continue;
            var place = from.LapFraction + (way * share);
            if (place >= 1) now = to with { SeenAt = now.SeenAt };
            now.LapFraction = place - MathF.Floor(place);
        }
        var player = frame.Player;
        var gain = (next.Player.Speed - before.Player.Speed) / (float)passed;
        player.Speed = before.Player.Speed + (gain * (float)passed * share);
        _fastest = Math.Max(_fastest, player.Speed);
        // Steady and far from the top speed: he is in a corner.
        (player.Brake, player.Throttle) = gain < -4 ? (0.6f, 0f) : gain < -0.8f ? (0f, 0f) : gain < 0.8f && player.Speed < _fastest * 0.75f ? (0f, 0.5f) : (0f, 1f);
        // The slower and the steadier, the harder he turns. Every corner to the other side, so that two of them do not become one.
        var force = player.Speed < _fastest * 0.75f ? 14 * Math.Max(0, 1 - (MathF.Abs(gain) / 8)) : 0;
        if (force == 0 && _turns) _side = -_side;
        _turns = force > 0;
        (player.LongAccel, player.YawRate, player.Steering) = (gain, _side * force / Math.Max(player.Speed, 5), 0);
        (player.ForwardSpeed, player.SideSpeed) = (player.Speed, 0);
    }

    private static void Copy(Frame from, Frame to)
    {
        to.Clear();
        (to.Sim, to.Known, to.Tick, to.SessionTime, to.Clock, to.SessionId, to.SessionIndex, to.Phase) = (from.Sim, from.Known, from.Tick, from.SessionTime, from.Clock, from.SessionId, from.SessionIndex, from.Phase);
        (to.TimeRemaining, to.LapLimit, to.Flags, to.PlayerIndex, to.CarCount, to.Weather, to.TimeOfDay) = (from.TimeRemaining, from.LapLimit, from.Flags, from.PlayerIndex, from.CarCount, from.Weather, from.TimeOfDay);
        from.Cars.CopyTo(to.Cars, 0);
        var (a, b) = (from.Player, to.Player);
        (b.Driving, b.InGarage, b.InReplay, b.Speed, b.FuelLitres, b.FuelFraction, b.FuelUseKgPerHour) = (a.Driving, a.InGarage, a.InReplay, a.Speed, a.FuelLitres, a.FuelFraction, a.FuelUseKgPerHour);
        (b.Incidents, b.TeamIncidents, b.CurrentLapTime, b.InPitStall, b.PitServiceActive, b.PitRequest) = (a.Incidents, a.TeamIncidents, a.CurrentLapTime, a.InPitStall, a.PitServiceActive, a.PitRequest);
        (b.RepairSeconds, b.OptionalRepairSeconds, b.PitFuelRequest, b.Heading) = (a.RepairSeconds, a.OptionalRepairSeconds, a.PitFuelRequest, a.Heading);
        a.CarcassTemp.CopyTo(b.CarcassTemp, 0);
        a.TyreWear.CopyTo(b.TyreWear, 0);
    }
}
