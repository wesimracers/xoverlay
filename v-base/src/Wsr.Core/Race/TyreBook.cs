using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

public enum TyreZone : byte { Left, Middle, Right }

/// <summary>
/// Tyres of the player in detail and of everybody else as far as the game tells. iRacing shows temperature and wear only
/// after a stop, so every value carries its age, and the wear in between is estimated from what was learned at stops.
/// What it shows then belongs to the tyres that came in: after a change it goes on showing the old set until the next stop.
/// </summary>
public sealed partial class TyreBook : RaceModule
{
    private const int Zones = PlayerSample.Zones, Wheels = PlayerSample.Wheels;
    /// <summary>With half of the tread gone a tyre costs real time, a second a lap and more.</summary>
    internal const float Worn = 0.5f;
    /// <summary>Tread does not grow: more than this is another tyre.</summary>
    private const float NewTread = 0.002f, AsNew = 0.995f;
    private const float FewestLaps = 2, AgingLaps = 3;

    private readonly float[] _temps = new float[Zones], _tread = new float[Wheels], _atLine = new float[Wheels], _rates = new float[Wheels];
    /// <summary>The last certain tread of each tyre and where it was certain: when it was fitted, or measured; NaN when that is a guess. Lost = what it has lost since then as far as we know.</summary>
    private readonly (float Tread, double At, double Clock, double Lost)[] _certain = new (float, double, double, double)[Wheels];
    private TyreNote _note = new();
    private KnowledgeKey? _key;
    private KnowledgeKey _classKey;
    private int _me = -1, _tyresFrom = -1, _laps, _track;
    private char _mark;
    /// <summary>Laps driven in this session, and the distance and clock at which temperature and wear were measured last.</summary>
    private double _distance, _readFrom, _readAt;
    private bool _met, _agingTold;

    public TyreBook(RaceState race) : base(race) => Reset();

    /// <summary>The game measures while the car drives. False in iRacing: only while it stands in the pits.</summary>
    private bool Live => Frame.Sim != Sim.IRacing;

    /// <summary>Carcass temperature in Celsius. After a change of tyres in iRacing still that of the set that came in.</summary>
    public Reading Temperature(Wheel wheel, TyreZone zone) => Aged(_temps[((int)wheel * 3) + (int)zone], _readAt);

    /// <summary>Tread left in the worst zone, 0..1. Tyres that were new and that nobody has measured since are unknown: laps later "they were new" says nothing about them.</summary>
    public Reading Tread(Wheel wheel)
    {
        var (tread, at, clock, lost) = _certain[(int)wheel];
        if (float.IsNaN(tread)) return Reading.Unknown;
        var age = (float)(Race.Now - clock);
        if (_distance <= at) return new Reading(tread, Trust.Measured, age);
        if (!double.IsNaN(lost)) return new Reading((float)Math.Max(0, tread - lost), Trust.Estimated, age);
        return tread > AsNew && Laps != 0 ? Reading.Unknown : new Reading(tread, Trust.Old, age);
    }

    /// <summary>Tread lost per lap, 0..1, of the compound now fitted.</summary>
    public Reading WearPerLap(Wheel wheel) => Reading.Estimated(_rates[(int)wheel]);

    /// <summary>
    /// Seconds per lap that one more lap on these tyres costs, without the effect of fuel, track and traffic. Unknown until
    /// stops for fuel only or different fills have separated tyres from fuel.
    /// </summary>
    public Reading Fade { get; private set; } = Reading.Unknown;
    /// <summary>Laps until the worst tyre is worn to the point where it costs real time.</summary>
    public Reading LapsLeft { get; private set; } = Reading.Unknown;
    /// <summary>Laps on the player's current tyres, -1 when unknown.</summary>
    public int Laps => LapsOf(Race.Me);
    /// <summary>Laps since temperature and wear were last measured, -1 when we have not seen it yet.</summary>
    public int LapsSinceReading => double.IsNaN(_readAt) ? -1 : Math.Max(0, (int)(_distance - _readFrom));

    public override void Reset()
    {
        Array.Clear(_cars);
        (_note, _key) = (new TyreNote(), null);
        ForgetOwn(-1);
    }

    public override void Forget(int car) => _cars[car] = default;

    /// <summary>
    /// The car may only be known when the driver sits in it, and after the race the game may have forgotten it again. In a new
    /// car the last one of its class gives a first idea, after a big update of the game the old numbers do.
    /// </summary>
    private void Recall()
    {
        if (Info is not { Track.Key.Length: > 0, PlayerCar.Path.Length: > 0 }) return;
        _key = new KnowledgeKey("tyres", Info.Sim, Info.Track.Key, Info.PlayerCar.Path);
        _classKey = _key.Value with { Car = Info.Driver(_me)?.ClassName ?? "" };
        if (Race.Knowledge.Load(_key.Value, ResourceJson.Default.TyreNote) is { } note) _note = note.AsStart(GameUpdate.Between(Info.Sim, note.GameBuild, Info.GameBuild) ? TyreNote.KeepAsHint : TyreNote.KeepLaps);
        else if (Race.Knowledge.Load(_classKey, ResourceJson.Default.TyreNote) is { } hint) _note = hint.AsStart(TyreNote.KeepAsHint);
        ShowRates();
        ShowFade();
    }

    public override void Store()
    {
        if (!_note.HasNews || _key is not { } key) return;
        var note = _note.Copy() with { GameBuild = Info.GameBuild };
        Race.Knowledge.Save(key, note, ResourceJson.Default.TyreNote);
        if (_classKey.Car.Length > 0) Race.Knowledge.Save(_classKey, note, ResourceJson.Default.TyreNote);
    }

    public override void Update()
    {
        for (var car = 0; car < Frame.CarCount; car++) Judge(car, ref _cars[car]);
        if (Race.Me < 0)
        {
            LapsLeft = Reading.Unknown;
            return;
        }
        if (Race.Me != _me) ForgetOwn(Race.Me);
        if (_key is null) Recall();
        if (Frame.PlayerCar.InWorld) Drive(Frame.PlayerCar.RaceDistance);
        Measure();
        NoticeNewTyres(Race.Pits[_me]);
        FollowLaps(Race.Laps[_me].All);
        LookAhead();
    }

    private void ForgetOwn(int me)
    {
        (_me, _tyresFrom, _laps, _track, _mark) = (me, -1, 0, 0, TyreMark.Unknown);
        (_distance, _readFrom, _readAt, _met, _agingTold) = (0, 0, double.NaN, false, false);
        foreach (var values in (ReadOnlySpan<float[]>)[_temps, _tread, _atLine, _rates]) Array.Fill(values, float.NaN);
        Array.Fill(_certain, (float.NaN, 0, 0, 0));
        Fade = LapsLeft = Reading.Unknown;
    }

    private Reading Aged(float value, double clock)
    {
        if (float.IsNaN(value) || double.IsNaN(clock)) return Reading.Unknown;
        var age = (float)(Race.Now - clock);
        return new Reading(value, age < 2 ? Trust.Measured : Trust.Old, age);
    }

    // ---- the player's tyres ----

    /// <summary>Step by step at the rate of the track as it is now: tread that a wet track has cost does not come back when it dries.</summary>
    private void Drive(double distance)
    {
        for (var wheel = 0; wheel < Wheels; wheel++) _certain[wheel].Lost += (distance - _distance) * _rates[wheel];
        _distance = distance;
    }

    /// <summary>A new measurement: every frame in a live game, in iRacing when the numbers change.</summary>
    private void Measure()
    {
        var player = Frame.Player;
        var news = false;
        for (var i = 0; i < Zones; i++)
        {
            if (float.IsNaN(player.CarcassTemp[i]) || player.CarcassTemp[i] == _temps[i]) continue;
            (_temps[i], news) = (player.CarcassTemp[i], true);
        }
        for (var wheel = 0; wheel < Wheels; wheel++)
        {
            var tread = Math.Min(player.TyreWear[wheel * 3], Math.Min(player.TyreWear[(wheel * 3) + 1], player.TyreWear[(wheel * 3) + 2]));
            // Another tyre, or a teammate drives at his own PC and nothing is known here: then this lap teaches nothing.
            if (!(tread <= _certain[wheel].Tread + NewTread)) _atLine[wheel] = float.NaN;
            if (!(tread >= 0) || (tread == _tread[wheel] && !Live)) continue;
            news = true;
            _tread[wheel] = tread;
            // What iRacing shows when we come is from before, and nobody knows which set it was.
            if (!Live && !_met) continue;
            var (before, at, _, _) = _certain[wheel];
            if (!Live && _distance - at >= FewestLaps && before > tread) Learn(wheel, before - tread, (float)(_distance - at), (int)(_distance - at));
            _certain[wheel] = (tread, _distance, Race.Now, 0);
        }
        if (!news) return;
        if (Live || _met) (_readAt, _readFrom) = (Race.Now, _distance);
        _met = true;
    }

    /// <summary>
    /// New tyres are whole. Out of the garage and at the start all four are new. In between the crew tells which ones; after a
    /// teammate's stop in a race that is a guess, and such a set does not teach how fast tyres wear.
    /// </summary>
    private void NoticeNewTyres(CarPits pits)
    {
        if (pits.TyresFrom == _tyresFrom) return;
        _tyresFrom = pits.TyresFrom;
        _agingTold = false;
        if (Live && _readAt == Race.Now) return;
        var hasLeft = !double.IsNaN(pits.LeftAt);
        var changed = hasLeft ? Race.Pits.TyresChanged : PitService.None;
        var isGuess = changed == PitService.None && hasLeft && Race.Session.IsRace;
        if (changed == PitService.None) changed = PitService.AllTyres;
        for (var wheel = 0; wheel < Wheels; wheel++)
            if (_tyresFrom < 0) _certain[wheel] = (float.NaN, 0, 0, 0);
            else if ((changed & (PitService)(1 << wheel)) != 0) _certain[wheel] = (1, isGuess ? double.NaN : _distance, Race.Now, 0);
    }

    private void FollowLaps(ReadOnlySpan<LapRecord> laps)
    {
        if (laps.Length == _laps) return;
        _laps = laps.Length;
        if (laps.Length == 0) return;
        for (var wheel = 0; wheel < Wheels && Live; wheel++)
        {
            // A lap through the pits or behind a safety car costs less, and may end on other tyres.
            if (laps[^1].CountsForFuel && _atLine[wheel] >= _tread[wheel]) Learn(wheel, _atLine[wheel] - _tread[wheel], 1, 1);
            _atLine[wheel] = _tread[wheel];
        }
        if (_mark != TyreMark.Unknown && TyreFade.Find(Race, _me, _mark) is { Laps: > 0 } fade) _note.For(_mark, TyreNote.DryTrack).Fade = fade.PerLap;
        ShowFade();
    }

    /// <param name="over">The newest so many laps: how wet was the track on most of them?</param>
    private void Learn(int wheel, float lost, float laps, int over)
    {
        if (Mark(_me) == TyreMark.Unknown) return;
        var all = Race.Laps[_me].All;
        Span<int> count = stackalloc int[3];
        for (var i = Math.Max(0, all.Length - over); i < all.Length; i++) count[TyreNote.TrackOf(all[i].Wetness)]++;
        var track = count[0] >= count[1] && count[0] >= count[2] ? 0 : count[1] >= count[2] ? 1 : 2;
        _note.For(Mark(_me), track).Add(wheel, lost, laps);
        ShowRates();
    }

    /// <summary>What this kind of tyre loses per lap, on a track like now if that is known, else on any.</summary>
    private void LookAhead()
    {
        var track = TyreNote.TrackOf(Frame.Weather.Wetness);
        if (Mark(_me) != _mark || track != _track)
        {
            (_mark, _track) = (Mark(_me), track);
            ShowRates();
            ShowFade();
        }
        var left = float.PositiveInfinity;
        for (var wheel = 0; wheel < Wheels; wheel++) left = Math.Min(left, Math.Max(0, Tread((Wheel)wheel).Value - Worn) / _rates[wheel]);
        LapsLeft = float.IsFinite(left) ? Reading.Estimated(left) : Reading.Unknown;
        if (_agingTold || !(left < AgingLaps)) return;
        _agingTold = true;
        Race.Events.Add(RaceEventKind.TyresAging, _me, value: left);
    }

    private void ShowRates()
    {
        for (var wheel = 0; wheel < Wheels; wheel++)
        {
            _rates[wheel] = _note.RateOf(_mark, _track, wheel);
            // Laps driven before anybody knew a rate count at this one.
            if (double.IsNaN(_certain[wheel].Lost)) _certain[wheel].Lost = (_distance - _certain[wheel].At) * _rates[wheel];
        }
    }

    private void ShowFade() => Fade = Reading.Estimated(_note.FadeOf(_mark, _track));
}
