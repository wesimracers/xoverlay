using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Ui.Pages;

namespace Wsr.Core.Review;

/// <summary>How far the evening is, seen from the race.</summary>
public enum RaceStage : byte { NoCar, Practice, BeforeStart, Racing, Over }

/// <summary>What the page before the race shows of the running session. A copy: it is made on the race thread and read by the window.</summary>
/// <param name="Turns">Corners of the track, 0 when the game does not say.</param>
/// <param name="Needs">See <see cref="Readiness.Of"/>.</param>
/// <param name="PointsLimit">Incident points at which the first penalty comes, 0 without a limit, -1 when this game counts none.</param>
public sealed record Preparation(RaceStage Stage, string TrackKey, string Track, int Turns, string Car, IReadOnlyList<Need> Needs, float LapSeconds, IReadOnlyList<(char Letter, StopOption Plan)> Plans, int PointsLimit)
{
    public static readonly Preparation Empty = new(RaceStage.NoCar, "", "", 0, "", [], float.NaN, [], 0);

    public Sim Sim { get; init; }
    /// <summary>See <see cref="RaceState.FuelRatio"/>.</summary>
    public float FuelRatio { get; init; } = float.NaN;
    /// <summary>Laps of the race as far as anybody can tell beforehand, 0 when nobody can.</summary>
    public int Laps { get; init; }
    /// <summary>Where it has gone wrong again and again on other evenings, strongest first, each with its place in words.</summary>
    public IReadOnlyList<(string Where, HotSpot Spot)> Trouble { get; init; } = [];

    public static Preparation Of(RaceState race, Remembered earlier)
    {
        var info = race.Info;
        if (race.Me < 0 || info.Driver(race.Me) is not { } driver) return Empty;
        var stage = !race.Session.IsRace ? RaceStage.Practice : race.Laps[race.Me].Finished || race.Session.Phase == SessionPhase.CoolDown ? RaceStage.Over : race.Session.Racing ? RaceStage.Racing : RaceStage.BeforeStart;
        var limit = race.Incidents.Points < 0 ? -1 : Math.Max(0, IncidentBook.NextLimit(0, info.Rules));
        return new(stage, info.Track.Key, SessionNotes.TrackName(info.Track), info.Track.TurnCount, info.PlayerCar.Name.Length > 0 ? info.PlayerCar.Name : driver.CarName, Readiness.Of(race, earlier), Readiness.LapOf(race, driver), race.Strategy.Letters, limit)
        {
            Sim = info.Sim, FuelRatio = race.FuelRatio, Laps = LapsOf(info, Readiness.LapOf(race, driver)),
            Trouble = [.. race.Incidents.HotSpots.Where(spot => spot.Proven).Select(spot => (SessionNumbers.WordsFor(race, race.Track.PlaceOfMistake(spot.Fraction)), spot))],
        };
    }

    private static int LapsOf(RaceInfo info, float lap) => info.Sessions.FirstOrDefault(session => session.Kind == SessionKind.Race) switch
    {
        { LapLimit: > 0 and var laps } => laps,
        { TimeLimit: > 0 and var seconds } when lap > 0 => (int)Math.Ceiling(seconds / lap),
        _ => 0,
    };
}

/// <summary>Looks at the race once per second, and only while somebody looks at the page.</summary>
public sealed class PreparationWatch : IPreparation
{
    /// <summary>Milliseconds. What was made for somebody who looked an hour ago is not shown.</summary>
    private const long Fresh = 3000;
    private volatile Look? _last;
    private volatile bool _wanted;
    private double _nextLook;
    private Remembered? _earlier;
    private (int Epoch, string Track, string Car, bool Wet) _of;

    public Preparation? Now
    {
        get
        {
            _wanted = true;
            return _last is { } last && Environment.TickCount64 - last.At < Fresh ? last.Seen : null;
        }
    }

    /// <summary>After every frame, on the race thread.</summary>
    public void Follow(RaceState race)
    {
        if (!_wanted || race.Now < _nextLook) return;
        (_wanted, _nextLook) = (false, race.Now + 1);
        var here = (race.Epoch, race.Info.Track.Key, race.Info.PlayerCar.Path, race.Track.IsWet);
        if (_earlier is null || here != _of) (_earlier, _of) = (Remembered.Of(race), here);
        _last = new Look(Preparation.Of(race, _earlier), Environment.TickCount64);
    }

    private sealed record Look(Preparation Seen, long At);
}
