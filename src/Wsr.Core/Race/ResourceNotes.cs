using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

// What fuel, tyres and weather keep for next time.

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(UseNote))]
[JsonSerializable(typeof(TyreNote))]
[JsonSerializable(typeof(WetNote))]
internal sealed partial class ResourceJson : JsonSerializerContext;

/// <summary>Use per lap: the middle one, the spread, and the laps behind it. 0 laps = only a hint, good as long as nothing better is known.</summary>
internal sealed record LapUse(float PerLap, float Noise, int Laps)
{
    public static readonly LapUse Unknown = new(float.NaN, float.NaN, 0);
}

/// <summary>What laps in this car on this track have used so far, litres or percent.</summary>
internal sealed record UseNote : KnowledgeDocument
{
    /// <summary>Earlier sessions together never count for more than this, so that a new season or another way to drive is learned in one evening.</summary>
    private const int KeepLaps = 10;
    private const int MostLaps = 60, FewestLaps = 3;

    public LapUse Dry { get; init; } = LapUse.Unknown;
    public LapUse Wet { get; init; } = LapUse.Unknown;

    /// <summary>Adds the laps of one session, or gives back the same note when they say nothing.</summary>
    public UseNote With(ReadOnlySpan<LapRecord> laps, ResourceKind kind, float most)
    {
        var (dry, wet) = (Add(Dry, laps, kind, false, most), Add(Wet, laps, kind, true, most));
        return ReferenceEquals(dry, Dry) && ReferenceEquals(wet, Wet) ? this : this with { Dry = dry, Wet = wet };
    }

    /// <summary>What another car of the class has used, or this one in an older game: better than nothing for the first lap, and gone after it.</summary>
    public UseNote AsHint() => this with { Dry = Dry with { Laps = 0 }, Wet = Wet with { Laps = 0 } };

    public static float Of(in LapRecord lap, ResourceKind kind) => kind == ResourceKind.Fuel ? lap.FuelUsed : lap.EnergyUsed;

    /// <summary>The use of the newest laps on this kind of tyre that count, newest first.</summary>
    public static int Newest(ReadOnlySpan<LapRecord> laps, ResourceKind kind, bool wet, float most, Span<float> uses)
    {
        var count = 0;
        for (var i = laps.Length - 1; i >= 0 && count < uses.Length; i--)
            if (laps[i].CountsForFuel && (TyreMark.KindOf(laps[i].Tyre) == TyreKind.Wet) == wet && Of(laps[i], kind) is var use && use > 0 && use < most) uses[count++] = use;
        return count;
    }

    /// <summary>As large as a standard deviation, but one strange lap does not blow it up.</summary>
    public static float SpreadOf(ReadOnlySpan<float> uses)
    {
        var (mean, spread) = (0f, 0f);
        foreach (var use in uses) mean += use / uses.Length;
        foreach (var use in uses) spread += MathF.Abs(use - mean) / uses.Length;
        return spread * 1.25f;
    }

    private static LapUse Add(LapUse before, ReadOnlySpan<LapRecord> laps, ResourceKind kind, bool wet, float most)
    {
        Span<float> uses = stackalloc float[MostLaps];
        uses = uses[..Newest(laps, kind, wet, most, uses)];
        if (uses.Length < FewestLaps) return before;
        var spread = SpreadOf(uses);
        uses.Sort();
        var weight = Math.Min(before.Laps, KeepLaps) / (float)(Math.Min(before.Laps, KeepLaps) + uses.Length);
        return weight == 0 ? new LapUse(uses[uses.Length / 2], spread, uses.Length)
            : new LapUse((before.PerLap * weight) + (uses[uses.Length / 2] * (1 - weight)), (before.Noise * weight) + (spread * (1 - weight)), before.Laps + uses.Length);
    }
}

/// <summary>What one compound has lost so far on one state of the track, wheel by wheel, and what a lap of age costs in seconds.</summary>
internal sealed class TyreUse
{
    public char Tyre { get; init; }
    /// <summary>See <see cref="TyreNote.TrackOf"/>.</summary>
    public int Track { get; init; }
    public float[] Lost { get; init; } = new float[PlayerSample.Wheels];
    public float[] Laps { get; init; } = new float[PlayerSample.Wheels];
    public float Fade { get; set; } = float.NaN;

    public void Add(int wheel, float lost, float laps) => (Lost[wheel], Laps[wheel]) = (Lost[wheel] + lost, Laps[wheel] + laps);
}

/// <summary>What was learned about the tyres of one car on one track.</summary>
internal sealed record TyreNote : KnowledgeDocument
{
    /// <summary>Earlier sessions together count for so many laps: one stint of today weighs more. Those of another car or an older game hardly count.</summary>
    public const float KeepLaps = 10, KeepAsHint = 1;
    public const int DryTrack = 0;

    public List<TyreUse> Uses { get; init; } = [];

    [JsonIgnore]
    public bool HasNews { get; private set; }

    /// <summary>Tyres wear differently on a dry, a damp and a wet track: 0, 1 and 2.</summary>
    public static int TrackOf(int wetness) => wetness switch { <= 2 => DryTrack, 3 => 1, _ => 2 };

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

/// <summary>What a lap on wets in the wet takes, as a share of the best dry lap.</summary>
internal sealed record WetNote : KnowledgeDocument
{
    public float Pace { get; init; } = float.NaN;
    public int Cars { get; init; }
}
