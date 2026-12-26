using Wsr.Core.Model;

namespace Wsr.Core.Games.IRacing;

/// <summary>
/// The game counts incident points in one place, and in another it says for a single tick what happened: up to a quarter of a
/// second earlier, sometimes a little later. Both together make one report.
/// </summary>
internal sealed class IncidentWatch
{
    private const double SaidBefore = 0.5, WaitForWord = 0.2;
    /// <summary>So many points at once are no incident but a row that makes no sense. In what is learned about this track it would stand for ever.</summary>
    private const int Absurd = 100;
    private double _saidAt, _countedAt;
    private int _points, _added, _said;

    public IncidentWatch() => Forget();

    public void Forget() => (_saidAt, _countedAt, _points, _added, _said) = (double.NaN, double.NaN, -1, 0, 0);

    /// <param name="word">The game's number for what happened, 0 = nothing.</param>
    public void Follow(Frame frame, int car, double time, int points, int word)
    {
        word &= 0xFF;
        if (word != 0 && Weight(word) >= Weight(_said)) (_said, _saidAt) = (word, time);
        if (_points >= 0 && points - _points is > 0 and < Absurd)
        {
            if (_added == 0) _countedAt = time;
            _added += points - _points;
        }
        _points = points;
        if (_added > 0 && (_said != 0 || !(time - _countedAt < WaitForWord)))
        {
            frame.Report(new GameReport(GameReportKind.Incident, car, -1, _added, CauseOf(_said)));
            (_added, _said) = (0, 0);
        }
        if (_said == 0 || time - _saidAt < SaidBefore) return;
        // A light touch costs no points. Everything else without points is an incident in a session that does not count them.
        if (Weight(_said) == 0) frame.Report(new GameReport(GameReportKind.Contact, car, -1, float.NaN, CauseOf(_said)));
        _said = 0;
    }

    /// <summary>Points it costs on asphalt.</summary>
    private static int Weight(int word) => word switch { 8 => 4, 1 or 5 or 6 => 2, 2 or 3 => 1, _ => 0 };

    private static IncidentCause CauseOf(int word) => word switch
    {
        1 => IncidentCause.LossOfControl, 2 or 3 => IncidentCause.OffTrack, 4 or 5 or 6 => IncidentCause.WallContact, 7 or 8 => IncidentCause.CarContact, _ => IncidentCause.Unknown,
    };
}
