using Wsr.Core.Model;

namespace Wsr.Core.Race;

public enum HazardKind : byte { None, SlowCar, StoppedCar, OffTrackCar, PitExit }

/// <summary>Cars the player will meet soon.</summary>
public struct TrafficItem
{
    /// <summary>The first car of the group.</summary>
    public int Car;
    /// <summary>Cars that follow each other within 1.5 seconds count as one group.</summary>
    public int GroupSize;
    /// <summary>Seconds on the road from the player, always positive.</summary>
    public float Seconds;
    public float Metres;
    /// <summary>Seconds until they are side by side, NaN when they will not meet.</summary>
    public float MeetsIn;
    /// <summary>Place on the lap where they meet, NaN when unknown.</summary>
    public float MeetsAt;
    /// <summary>Corner number of that place, 0 when on a straight or unknown.</summary>
    public int MeetsCorner;
    /// <summary>The place may be named: it is close in time, and today's forecasts have been right often enough.</summary>
    public bool PlaceSure;
    public HazardKind Hazard;
}

/// <summary>Who comes from behind, who is in the way, what is dangerous, and what stands beside the car.</summary>
public sealed class TrafficRadar(RaceState race) : RaceModule(race)
{
    /// <summary>Cars beside the player as the game reports it. iRacing knows only left and right, never how far.</summary>
    public SideBySide Beside => Frame.Player.Beside;
    /// <summary>Faster classes behind within 12 seconds, closest first.</summary>
    public ReadOnlySpan<TrafficItem> FasterBehind => default;
    /// <summary>Slower classes ahead within 8 seconds, closest first.</summary>
    public ReadOnlySpan<TrafficItem> SlowerAhead => default;
    /// <summary>Slow, stopped or returning cars ahead within 8 seconds, closest first.</summary>
    public ReadOnlySpan<TrafficItem> Hazards => default;

    /// <summary>The gap to the car ahead shrinks dangerously fast: at most 5 s away and closing by 0.8 s per second for two seconds.</summary>
    public bool ClosingFast { get; private set; }
    public int ClosingCar { get; private set; } = -1;
    public float ClosingGap { get; private set; } = float.NaN;
    /// <summary>A car that is a lap ahead, or a faster class, is right behind.</summary>
    public bool LetPass { get; private set; }
    /// <summary>After a spin or stop: seconds until the next car comes past, NaN when not needed.</summary>
    public float RejoinGap { get; private set; } = float.NaN;
    /// <summary>Seconds the traffic has cost the player so far, an estimate.</summary>
    public float TimeLost { get; private set; }

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
