using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Web;

/// <summary>All that the sign on the door knows about a race.</summary>
/// <param name="Left">Seconds: in a race until the driver takes the flag, otherwise until the session ends. NaN = unknown.</param>
/// <param name="ToStop">Seconds until his next planned stop, 0 = he is in the pit lane, NaN = none is planned.</param>
/// <param name="Session">Another number for every session.</param>
internal readonly record struct DoorFacts(bool Driving, SessionKind Kind, bool Finished, double Left, double ToStop, int Session = 0)
{
    public static DoorFacts Of(RaceState race)
    {
        var (session, finish, player) = (race.Session, race.Finish, race.Frame.Player);
        // While there is no forecast the clock is close enough, unless the last lap may come first.
        var left = !session.IsRace ? session.TimeLeft
            : finish.SecondsToGo >= 0 ? finish.SecondsToGo
            : race.Frame.LapLimit > 0 ? double.NaN
            : session.Phase < SessionPhase.Racing ? session.TimeLimit : session.TimeLeft;
        return new DoorFacts(race.Live && race.Me >= 0 && player is { Driving: true, InReplay: false }, session.Kind, finish.Finished, left, ToStopOf(race), race.Epoch);
    }

    private static double ToStopOf(RaceState race)
    {
        if (race.Me < 0 || race.Session.Phase != SessionPhase.Racing) return double.NaN;
        if (race.Pits[race.Me].InLane) return 0;
        var secondsPerLap = race.Finish.SecondsToGo / race.Finish.LapsToGo;
        foreach (var stop in race.Strategy.Plan?.Stops ?? [])
            if ((stop.Lap - race.Frame.Cars[race.Me].RaceDistance) * secondsPerLap is > 0 and var seconds) return seconds;
        return double.NaN;
    }
}

/// <summary>
/// What a phone on the door of the room says: may somebody come in, and if not, when. These words are all that leaves this
/// PC, never a name, a place or a gap. Belongs to the race thread.
/// </summary>
internal sealed class DoorSign
{
    /// <summary>Minutes from the flag until he is out of the car.</summary>
    private const double AfterTheRace = 5;
    /// <summary>Seconds out of the car, or without news from the game, before he counts as free. A visit to the garage or a game that hangs opens no door.</summary>
    private const double Patience = 30;
    private static readonly string[] Free = ["Free"];
    private IReadOnlyList<string> _words = Free;
    private double _drove = double.NegativeInfinity;
    private DateTime _freeAt;
    private int _session;

    /// <summary>The first one is written large.</summary>
    /// <param name="now">Clock time of this PC.</param>
    /// <param name="clock">Our steady clock.</param>
    public IReadOnlyList<string> Say(in DoorFacts facts, DateTime now, double clock)
    {
        if (facts.Driving) (_drove, _words) = (clock, facts.Kind switch
        {
            SessionKind.Race => InTheRace(facts, now),
            SessionKind.Qualifying when facts.Left > 0 => ["QUIET", Minutes(facts.Left)],
            SessionKind.Testing or SessionKind.Practice or SessionKind.WarmUp => ["Come in"],
            _ => ["QUIET"],
        });
        else if (clock - _drove > Patience) _words = Free;
        return _words;
    }

    private IReadOnlyList<string> InTheRace(in DoorFacts facts, DateTime now)
    {
        if (facts.Session != _session) (_session, _freeAt) = (facts.Session, default);
        // Right after the start and when the time is over, games have no clock for a moment: what was known before still holds.
        if (double.IsFinite(facts.Left))
        {
            var free = now.AddSeconds(facts.Left).AddMinutes(AfterTheRace);
            // A minute more or less is no news. After the flag the time only comes closer.
            if (_freeAt == default || (facts.Finished ? free < _freeAt : Math.Abs((free - _freeAt).TotalMinutes) > 1)) _freeAt = free;
        }
        if (facts.Finished && now >= _freeAt) return Free;
        List<string> words = ["RACING"];
        // At the start of a race of 24 hours the clock alone would say "in five minutes".
        if (_freeAt > now) words.Add($"Free at about {_freeAt:HH:mm}{(_freeAt.Date > now.Date && _freeAt > now.AddHours(12) ? " tomorrow" : "")}");
        if (facts.ToStop >= 0 && !facts.Finished) words.Add(facts.ToStop == 0 ? "Short break now" : $"Short break in {Minutes(facts.ToStop)}");
        return words;
    }

    private static string Minutes(double seconds) => $"{Math.Ceiling(seconds / 60)} min";
}
