using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What the other kind of tyre would do in one piece of the lap.</summary>
/// <param name="Gain">Seconds it would bring the driver there, negative when it would cost. NaN while nobody can tell.</param>
/// <param name="OnMine">Cars that this rests on: on his kind of tyre, and on the other one.</param>
public readonly record struct TyreSplit(float Gain, int OnMine, int OnOther);

/// <summary>The same question for a piece of the lap and for a single car: a road dries in one sector while another is still wet, and whoever has changed shows what it has brought.</summary>
public sealed partial class WeatherTrend
{
    /// <summary>Between two places of the lap, as shares of it.</summary>
    public TyreSplit OtherTyresIn(float from, float to)
    {
        var none = new TyreSplit(float.NaN, 0, 0);
        var kind = Race.Me < 0 ? TyreKind.Unknown : Race.Tyres.Kind(Race.Me);
        if (kind == TyreKind.Unknown) return none;
        var (first, last) = ((int)MathF.Round(from * Parts), (int)MathF.Round(to * Parts));
        Span<float> paces = stackalloc float[Frame.MaxCars];
        for (var car = 0; car < paces.Length; car++) paces[car] = float.IsNaN(_pace[car]) ? float.NaN : PaceIn(car, first, last);
        var other = kind == TyreKind.Dry ? TyreKind.Wet : TyreKind.Dry;
        var classId = Info.Driver(Race.Me)?.ClassId ?? -1;
        var (mine, others) = (Gather(paces, kind, classId), Gather(paces, other, classId));
        if (mine.Cars < 3 || others.Cars < 3) (mine, others) = (Gather(paces, kind, -1), Gather(paces, other, -1));
        if (mine.Cars == 0 || others.Cars == 0) return none;
        var seconds = 0f;
        for (var part = first; part < last; part++) seconds += Race.Field.Time(Race.Me, part) is > 0 and var time ? time : Race.Field.DryTime(Race.Me, part).Value;
        return new TyreSplit((1 - MathF.Exp(others.Pace - mine.Pace)) * seconds, mine.Cars, others.Cars);
    }

    /// <summary>
    /// Seconds a lap by which this car is quicker now than the cars on the other kind of tyre, with what is normal for each of them taken off: what its tyres bring it. Negative when they cost it.
    /// NaN when nobody is on the other kind, or before it has driven a round on its own.
    /// </summary>
    public float TyresBring(int car)
    {
        var kind = Race.Tyres.Kind(car);
        if (kind == TyreKind.Unknown || float.IsNaN(_pace[car])) return float.NaN;
        var others = Gather(_pace, kind == TyreKind.Dry ? TyreKind.Wet : TyreKind.Dry, -1);
        var own = _pace[car] - (_cars[car].Known > 0 ? _cars[car].Own : _middleOwn);
        return others.Cars == 0 ? float.NaN : (MathF.Exp(others.Pace - own) - 1) * _cars[car].Reference * MathF.Exp(_pace[car]);
    }

    /// <summary>The newest pass of a car through some parts against its reference lap. NaN when some of them are missing.</summary>
    private float PaceIn(int car, int first, int last)
    {
        Span<float> lap = stackalloc float[Parts];
        var isOwn = false;
        if (Info.Driver(car) is not { } driver || (!IsDryLap(car, lap, ref isOwn) && !IsClassLap(driver.ClassId, lap))) return float.NaN;
        var (driven, usual, used) = (0f, 0f, 0);
        for (var part = first; part < last; part++)
            if (Race.Field.PassedAt(car, part) > _cars[car].Since && Race.Field.Time(car, part) is var time && time > 0) (driven, usual, used) = (driven + time, usual + lap[part], used + 1);
        return used == 0 || used < (last - first) * EnoughParts / Parts ? float.NaN : MathF.Log(driven / usual);
    }
}
