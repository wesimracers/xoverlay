using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

public enum TyreZone : byte { Left, Middle, Right }

/// <summary>
/// Tyres of the player in detail and of everybody else as far as the game tells. iRacing shows temperature and wear only
/// after a stop, so every value carries its age, and the wear in between is estimated from what was learned at stops.
/// What it shows then belongs to the tyres that came in: after a change it goes on showing the old set until the next stop.
/// </summary>
public sealed class TyreBook : RaceModule
{
    private const int Zones = PlayerSample.Zones, Wheels = PlayerSample.Wheels;
    /// <summary>With half of the tread gone a tyre costs real time: in a recorded race one with 62% left was 1.4 seconds a lap slower than a new one.</summary>
    private const float Worn = 0.5f;
    /// <summary>Tread does not grow: more than this is another tyre.</summary>
    private const float NewTread = 0.002f;
    private const float FewestLaps = 2, AgingLaps = 3;
    /// <summary>Seconds. A compound number that does not hold for so long is a flicker; one that changes so soon after a stop was changed in it.</summary>
    private const double Flicker = 5, StillTheStop = 20;

    private readonly Fitted[] _cars = new Fitted[Frame.MaxCars];
    private readonly float[] _temps = new float[Zones], _tread = new float[Wheels], _atLine = new float[Wheels], _rates = new float[Wheels];
    /// <summary>The last certain tread of each tyre and where it was certain: when it was fitted, or measured.</summary>
    private readonly (float Tread, double At, double Clock)[] _certain = new (float, double, double)[Wheels];
    private TyreNote _note = new();
    private KnowledgeKey? _key;
    private KnowledgeKey _classKey;
    private int _me = -1, _tyresFrom = -1, _laps, _readLap = -1, _track;
    private char _mark;
    private double _distance, _readAt = double.NaN;
    private bool _met, _agingTold;

    public TyreBook(RaceState race) : base(race) => Reset();

    /// <summary>The game measures while the car drives. False in iRacing: only while it stands in the pits.</summary>
    private bool Live => Frame.Sim != Sim.IRacing;

    /// <summary>Carcass temperature in Celsius. After a change of tyres in iRacing still that of the set that came in.</summary>
    public Reading Temperature(Wheel wheel, TyreZone zone) => Aged(_temps[((int)wheel * 3) + (int)zone], _readAt);

    /// <summary>Tread left in the worst zone, 0..1.</summary>
    public Reading Tread(Wheel wheel)
    {
        var (tread, at, clock) = _certain[(int)wheel];
        if (float.IsNaN(tread)) return Reading.Unknown;
        var lost = (float)Math.Max(0, _distance - at) * _rates[(int)wheel];
        return Live || lost == 0 || float.IsNaN(lost) ? Aged(tread, clock) : new Reading(Math.Max(0, tread - lost), Trust.Estimated, (float)(Race.Now - clock));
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
    /// <summary>Laps since temperature and wear were last measured, 0 when live, -1 when we have not seen it yet.</summary>
    public int LapsSinceReading => _readLap < 0 ? -1 : Live ? 0 : Math.Max(0, (int)Math.Floor(_distance) - _readLap);

    /// <summary>
    /// The compound of a car, see <see cref="TyreMark"/>. iRacing's number alone is not proof: it is accepted when it changed
    /// during a stop, or when the pace fits. In a recorded race three cars showed wets for hours at full dry pace.
    /// </summary>
    public char Mark(int car) => (uint)car < (uint)_cars.Length ? _cars[car].Mark : TyreMark.Unknown;

    public TyreKind Kind(int car) => TyreMark.KindOf(Mark(car));

    /// <summary>Laps on the current tyres of any car, assuming new tyres at every real stop. -1 when unknown.</summary>
    public int LapsOf(int car) => (uint)car < (uint)_cars.Length && Frame.Cars[car].InWorld && Race.Pits[car].TyresFrom is >= 0 and var from ? Math.Max(0, Frame.Cars[car].LapsCompleted - from) : -1;

    public override void Reset()
    {
        Array.Clear(_cars);
        (_note, _key) = (new TyreNote(), null);
        ForgetOwn(-1);
    }

    public override void Forget(int car) => _cars[car] = default;

    /// <summary>
    /// The car may only be known when the driver sits in it, and after the race the game may have forgotten it again. In a new
    /// car the last one of its class gives a first idea.
    /// </summary>
    private void Recall()
    {
        if (Info is not { Track.Key.Length: > 0, PlayerCar.Path.Length: > 0 }) return;
        _key = new KnowledgeKey("tyres", Info.Sim, Info.Track.Key, Info.PlayerCar.Path);
        _classKey = _key.Value with { Car = Info.Driver(_me)?.ClassName ?? "" };
        if (Race.Knowledge.Load(_key.Value, ResourceJson.Default.TyreNote) is { } note) _note = note.AsStart(TyreNote.KeepLaps);
        else if (Race.Knowledge.Load(_classKey, ResourceJson.Default.TyreNote) is { } hint) _note = hint.AsStart(TyreNote.KeepOfClass);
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
        if (Frame.PlayerCar.InWorld) _distance = Frame.PlayerCar.RaceDistance;
        Measure();
        NoticeNewTyres(Race.Pits[_me]);
        FollowLaps(Race.Laps[_me].All);
        Forecast();
    }

    private void ForgetOwn(int me)
    {
        (_me, _tyresFrom, _laps, _readLap, _track, _mark) = (me, -1, 0, -1, 0, TyreMark.Unknown);
        (_distance, _readAt, _met, _agingTold) = (0, double.NaN, false, false);
        foreach (var values in (ReadOnlySpan<float[]>)[_temps, _tread, _atLine, _rates]) Array.Fill(values, float.NaN);
        Array.Fill(_certain, (float.NaN, 0, 0));
        Fade = LapsLeft = Reading.Unknown;
    }

    private Reading Aged(float value, double clock)
    {
        if (float.IsNaN(value) || double.IsNaN(clock)) return Reading.Unknown;
        var age = (float)(Race.Now - clock);
        return new Reading(value, age < 2 ? Trust.Measured : Trust.Old, age);
    }

    // ---- the player's tyres ----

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
            if (float.IsNaN(tread) || (tread == _tread[wheel] && !Live)) continue;
            news = true;
            _tread[wheel] = tread;
            if (Live && !(tread <= _certain[wheel].Tread + NewTread)) _atLine[wheel] = float.NaN;
            // What iRacing shows when we come is from before, and nobody knows which set it was.
            if (!Live && !_met) continue;
            var (before, at, _) = _certain[wheel];
            if (!Live && _distance - at >= FewestLaps && before > tread) Learn(wheel, before - tread, (float)(_distance - at), (int)(_distance - at));
            _certain[wheel] = (tread, _distance, Race.Now);
        }
        if (!news) return;
        if (Live || _met) (_readAt, _readLap) = (Race.Now, (int)Math.Floor(_distance));
        _met = true;
    }

    /// <summary>New tyres are whole. Which ones the crew has changed is only known after a stop that was driven; else all four are new.</summary>
    private void NoticeNewTyres(CarPits pits)
    {
        if (pits.TyresFrom == _tyresFrom) return;
        _tyresFrom = pits.TyresFrom;
        _agingTold = false;
        if (Live) return;
        var changed = double.IsNaN(pits.LeftAt) || Race.Pits.TyresChanged == PitService.None ? PitService.AllTyres : Race.Pits.TyresChanged;
        for (var wheel = 0; wheel < Wheels; wheel++)
            if (_tyresFrom < 0) _certain[wheel] = (float.NaN, 0, 0);
            else if ((changed & (PitService)(1 << wheel)) != 0) _certain[wheel] = (1, Math.Max(_distance, _tyresFrom), Race.Now);
    }

    private void FollowLaps(ReadOnlySpan<LapRecord> laps)
    {
        if (laps.Length == _laps) return;
        _laps = laps.Length;
        if (laps.Length == 0) return;
        for (var wheel = 0; wheel < Wheels && Live; wheel++)
        {
            if (_atLine[wheel] >= _tread[wheel]) Learn(wheel, _atLine[wheel] - _tread[wheel], 1, 1);
            _atLine[wheel] = _tread[wheel];
        }
        if (TyreFade.Find(Race, _me, _mark) is { Laps: > 0 } fade) _note.For(_mark, TyreNote.TrackOf(laps[^1].Wetness)).Fade = fade.PerLap;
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
    private void Forecast()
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
        for (var wheel = 0; wheel < Wheels; wheel++) _rates[wheel] = _note.RateOf(_mark, _track, wheel);
    }

    private void ShowFade() => Fade = Reading.Estimated(_note.FadeOf(_mark, _track));

    // ---- the compound of every car ----

    private struct Fitted
    {
        /// <summary>The compound we believe in. Doubted = nobody has seen it being fitted.</summary>
        public char Mark;
        public bool Doubted;
        /// <summary>What the game shows, without flickers, and what it showed before the car came in.</summary>
        public Steady<char> Shown;
        public char Outside;
        public double LeftAt, StopUntil;
        public int Laps, Against;
    }

    private void Judge(int car, ref Fitted fitted)
    {
        ref readonly var sample = ref Frame.Cars[car];
        if (!sample.InWorld || sample.Tyre == TyreMark.Unknown) return;
        if (Live)
        {
            fitted.Mark = sample.Tyre;
            return;
        }
        var pits = Race.Pits[car];
        fitted.Shown.Take(sample.Tyre, Race.Now, Flicker, out _);
        // Until the green flag everybody shows what he will start on. Who is first seen later has to prove it.
        if (fitted.Mark == TyreMark.Unknown || Race.Session is { IsRace: true, Racing: false }) (fitted.Mark, fitted.Doubted, fitted.LeftAt) = (fitted.Shown.Value, Race.Session is { IsRace: true, SawStart: false, Racing: true }, pits.LeftAt);
        if (!pits.LeftAt.Equals(fitted.LeftAt))
        {
            fitted.LeftAt = pits.LeftAt;
            if (!double.IsNaN(pits.LeftAt))
            {
                fitted.StopUntil = Race.Now + StillTheStop;
                // It already showed something else before the stop: is that a lie still, or the truth since now?
                fitted.Doubted |= fitted.Shown.Value != fitted.Mark && pits.TyresFrom == pits.StintFrom;
            }
        }
        if (Race.Now < fitted.StopUntil)
        {
            if (fitted.Shown.Value != fitted.Outside) (fitted.Mark, fitted.Doubted) = (fitted.Shown.Value, false);
        }
        else if (!pits.InLane && !pits.Unsure && !pits.Visiting) fitted.Outside = fitted.Shown.Value;
        if (fitted.Doubted && Race.Laps[car].All.Length != fitted.Laps) Test(car, ref fitted);
        fitted.Laps = Race.Laps[car].All.Length;
    }

    /// <summary>
    /// Compares a doubtful car with the rest of its class. Three laps in a row at the pace of the other kind, while the two
    /// kinds are clearly apart, say more than the number of the game.
    /// </summary>
    private void Test(int car, ref Fitted fitted)
    {
        const float near = 0.03f, apart = 0.05f;
        if (Race.Laps[car].All is not [.., { CountsForPace: true } lap]) return;
        var (dry, wet) = (PaceOf(car, TyreKind.Dry, lap.EndedAt), PaceOf(car, TyreKind.Wet, lap.EndedAt));
        // On a track that is nearly dry real wets are far too slow, whatever those cars do that show them.
        if (Frame.Weather.Wetness is 1 or 2) wet = dry * 1.1f;
        if (!(MathF.Abs((wet / dry) - 1) > apart)) return;
        var kind = MathF.Abs((lap.Time / dry) - 1) < near ? TyreKind.Dry : MathF.Abs((lap.Time / wet) - 1) < near ? TyreKind.Wet : TyreKind.Unknown;
        if (kind == TyreKind.Unknown) return;
        fitted.Against = kind == TyreMark.KindOf(fitted.Mark) ? 0 : fitted.Against + 1;
        if (fitted.Against < 3) return;
        (fitted.Mark, fitted.Doubted, fitted.Against) = (kind == TyreKind.Wet ? 'W' : 'D', false, 0);
    }

    /// <summary>The middle one of the newest laps of this class on this kind of tyre, NaN when nobody has just driven one.</summary>
    private float PaceOf(int car, TyreKind kind, double until)
    {
        Span<float> times = stackalloc float[Frame.MaxCars];
        var count = 0;
        for (var other = 0; other < Frame.CarCount; other++)
        {
            if (other == car || Kind(other) != kind || !Race.SameClass(car, other)) continue;
            if (Race.Laps[other].All is [.., { CountsForPace: true } lap] && until - lap.EndedAt < 300) times[count++] = lap.Time;
        }
        times[..count].Sort();
        return count == 0 ? float.NaN : times[count / 2];
    }
}

/// <summary>What one compound has lost so far on one state of the track, wheel by wheel, and what a lap of age costs in seconds.</summary>
internal sealed class TyreUse
{
    public char Tyre { get; init; }
    /// <summary>0 dry, 1 damp, 2 wet.</summary>
    public int Track { get; init; }
    public float[] Lost { get; init; } = new float[PlayerSample.Wheels];
    public float[] Laps { get; init; } = new float[PlayerSample.Wheels];
    public float Fade { get; set; } = float.NaN;

    public void Add(int wheel, float lost, float laps) => (Lost[wheel], Laps[wheel]) = (Lost[wheel] + lost, Laps[wheel] + laps);
}

/// <summary>What was learned about the tyres of one car on one track.</summary>
internal sealed record TyreNote : KnowledgeDocument
{
    /// <summary>Earlier sessions together count for so many laps: one stint of today weighs more. Those of another car hardly count.</summary>
    public const float KeepLaps = 10, KeepOfClass = 1;

    public List<TyreUse> Uses { get; init; } = [];

    [JsonIgnore]
    public bool HasNews { get; private set; }

    public static int TrackOf(int wetness) => wetness switch { <= 2 => 0, 3 => 1, _ => 2 };

    public TyreUse For(char tyre, int track)
    {
        HasNews = true;
        foreach (var use in Uses)
            if (use.Tyre == tyre && use.Track == track) return use;
        Uses.Add(new TyreUse { Tyre = tyre, Track = track });
        return Uses[^1];
    }

    /// <summary>Tread lost per lap. On a track like this one if that is known, else on the one with the most laps.</summary>
    public float RateOf(char tyre, int track, int wheel)
    {
        TyreUse? best = null;
        foreach (var use in Uses)
            if (use.Tyre == tyre && use.Laps[wheel] > 0 && (best is null || use.Track == track || (best.Track != track && use.Laps[wheel] > best.Laps[wheel]))) best = use;
        return best is null ? float.NaN : best.Lost[wheel] / best.Laps[wheel];
    }

    public float FadeOf(char tyre, int track)
    {
        foreach (var use in Uses)
            if (use.Tyre == tyre && use.Track == track) return use.Fade;
        return float.NaN;
    }

    /// <summary>A copy to go on learning with, in which everything so far weighs at most so many laps.</summary>
    public TyreNote AsStart(float laps) => this with { HasNews = false, Uses = [.. Uses.Select(use => Scaled(use, Math.Min(1, laps / use.Laps.Max())))] };

    /// <summary>A copy that nobody changes any more.</summary>
    public TyreNote Copy() => this with { Uses = [.. Uses.Select(use => Scaled(use, 1))] };

    private static TyreUse Scaled(TyreUse use, float share) => new() { Tyre = use.Tyre, Track = use.Track, Fade = use.Fade, Lost = [.. use.Lost.Select(lost => lost * share)], Laps = [.. use.Laps.Select(laps => laps * share)] };
}
