using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;

namespace Wsr.Tests;

/// <summary>The running session for the page before the race.</summary>
internal sealed class StandInPreparation(Preparation? now) : IPreparation
{
    public Preparation? Now { get; set; } = now;
}

/// <summary>Invented evenings for the pages before and after the race.</summary>
internal static class ReviewStage
{
    public static Preparation Practice() => new(RaceStage.Practice, "iracing-127", "Road Atlanta", 12, "Porsche 911 GT3 R",
    [
        new(NeedKind.PitLane, new(Trust.Unknown), 1, 24), new(NeedKind.Fuel, new(Trust.Estimated, 2), 5, 12), new(NeedKind.Pace, new(Trust.Estimated, 1), 5, 4), new(NeedKind.Map, new(Trust.Measured, 0, new DateTimeOffset(2026, 12, 3, 20, 0, 0, default)), 2, 0),
        new(NeedKind.Steering, new(Trust.Measured), 1, 0),
    ], 82, [], 25);

    public static Preparation Known() => Practice() with
    {
        Needs = [.. Practice().Needs.Select(need => need with { Known = new(Trust.Measured, 12, new DateTimeOffset(2026, 12, 3, 20, 0, 0, default)) })],
        Plans = [('A', new StopOption { Stops = [new(56, 88, float.NaN, 'D')] })], Laps = 112,
        Trouble =
        [
            ("turn 5", new HotSpot(0.41f, 9, 9, 5, 0.001f, Condition.ColdTyres, 3.1f) { With = 7, Usual = 0.2f, Strong = true }), ("after turn 10", new HotSpot(0.8f, 4, 6, 3, 0.02f, Condition.CloseTraffic, 1.8f) { With = 3, Usual = 0.3f }),
            ("at 57 % of the lap", new HotSpot(0.57f, 3, 3, 2, 0.04f, Condition.None, float.NaN)),
        ],
    };

    public static Preparation Grid() => Known() with
    {
        Stage = RaceStage.BeforeStart,
        Plans =
        [
            ('A', new StopOption { Stops = [new(38, 81, float.NaN, 'D'), new(75, 84, float.NaN, 'D')] }), ('B', new StopOption { Cost = 11, Stops = [new(56, 98, float.NaN, 'D')], Hinge = new(HingeKind.SaveLitresPerLap, 0.12f) }),
            ('C', new StopOption { Cost = 34, Stops = [new(20, 60, float.NaN, 'W'), new(66, 90, float.NaN, 'D')], Hinge = new(HingeKind.RainWithinMinutes, 25) }),
        ],
    };

    /// <summary>The last one belongs to another track.</summary>
    public static List<OwnRule> Rules() => [new() { Kind = OwnRuleKind.CalmUntilLap, Value = 14 }, new() { Kind = OwnRuleKind.LeaveRoomAtTurn, Value = 10, Track = "iracing-127" }, new() { Kind = OwnRuleKind.StopNoLaterThanLap, Value = 30, Track = "iracing-1" }];

    public static SessionRecord Race() => new()
    {
        Id = "261224-203015", At = DateTimeOffset.Now.Date.AddHours(8), Minutes = 164, Sim = Sim.IRacing, Kind = SessionKind.Race, Track = "Road Atlanta", TrackKey = "iracing-127", Car = "Porsche 911 GT3 R", CarPath = "porsche992rgt3", Class = "GT3",
        End = SessionEnd.Finished, ClassPlace = 4, CarsInClass = 14, StartedFrom = 7, Laps = 112, BestLap = 80.418f, Stops = 3, Incidents = 11, Driest = 1, Wettest = 1, HottestTrack = 31,
        People = [new(1001, "Bernhard Keller", "", "10", "GT3", 1, []), new(1002, "Eva Silva", "", "17", "GT3", 2, []), new(1003, "Cyril Novak", "", "24", "GT3", 3, [])],
        Bills =
        [
            new RaceBill
            {
                Number = "10", Name = "Bernhard Keller", Place = 1, Laps = 112, TheirLaps = 113, Gap = 96.4f,
                Lines =
                [
                    new(BillPart.Pace, 78.4f, 82.1f, 81.4f, 112, 112), new(BillPart.SlowLaps, 21.7f, 38.9f, 17.2f, 6, 3), new(BillPart.LapToLap, 3.1f, 9, 5.9f, 97, 100), new(BillPart.PitLane, -12.6f, 98.3f, 110.9f, 3, 3),
                    new(BillPart.InAndOutLaps, 1.6f, 14.2f, 12.6f, 6, 6), new(BillPart.FirstLap, 4.2f, 9.9f, 5.7f, 1, 1), new(BillPart.Traffic, 9.4f, 31, 21.6f, 40, 33),
                ],
                Sections = [0.01f, 0.02f, 0.03f, 0.02f, 0.05f, 0.02f, 0.01f, 0, -0.02f, -0.03f, 0.01f, 0.02f, 0.02f, 0.01f, 0.03f, 0.22f, 0.12f, 0.01f, 0.13f, 0.03f], Places = [new Place(PlaceKind.Turn, 10, "", 0.775f), new Place(PlaceKind.StraightAfterTurn, 12, "", 0.925f)],
            },
            new RaceBill { Number = "17", Name = "Eva Silva", Place = 2, Laps = 112, Gap = 41.2f, Lines = [new(BillPart.Pace, 50.4f, 82.1f, 81.65f, 112, 112), new(BillPart.SlowLaps, -9.2f, 38.9f, 48.1f, 6, 5)] },
            new RaceBill { Number = "24", Name = "Cyril Novak", Place = 3, Laps = 112, Gap = 12.8f, Lines = [new(BillPart.Pace, 5.6f, 82.1f, 82.05f, 112, 112), new(BillPart.PitLane, 7.2f, 98.3f, 91.1f, 3, 3)] },
        ],
        Calls =
        [
            new(3, "Three GTPs, nine seconds.", "", true), new(24, "Any lap from twenty-four to twenty-nine.", "", true), new(28, "Box this lap. Clean air.", "", null), new(41, "Fuel is good for six more laps.", "", false, "1.2 laps off", 1.2f),
            new(52, "P three stops within four laps.", "", true), new(60, "Slippery, turns six to eight.", "something newer took its place", null), new(77, "Hold. Thirty seconds each way, there is nothing to win here and a lot to lose.", "", null),
        ],
        Marks = [new(1930.2, 24, new Place(PlaceKind.Turn, 10, "", 0.775f), [], "one_moment_marked.wsr"), new(6126, 77, new Place(PlaceKind.Unknown, 0, "", 0.4f), [], "two_moment_marked.wsr")],
        Smoothness = new SmoothnessReport(161, [new Hitch(14, 84, 120, float.NaN, OwnWork.AsAlways, 0.9f, 94), new Hitch(31, 79, 120, float.NaN, OwnWork.AsAlways, 1.1f, 94, "Windows Update")]),
    };

    public static SessionRecord Out() => Race() with { End = SessionEnd.Retired, Laps = 45, ClassPlace = 12, Stops = 1, Bills = [new RaceBill { Number = "24", Name = "Cyril Novak", Place = 3, Laps = 45, TheirLaps = 112, Gap = 12.8f, Lines = [new(BillPart.Pace, 5.6f, 82.17f, 82.05f, 45, 45), new(BillPart.PitLane, 7.2f, 35.3f, 28.1f, 1, 1)] }], Smoothness = null, Calls = [] };

    public static SessionRecord Won() => Race() with
    {
        ClassPlace = 1, StartedFrom = 1,
        Bills =
        [
            new RaceBill
            {
                Number = "17", Name = "Eva Silva", Place = 2, Laps = 112, Gap = -8.7f,
                Lines =
                [
                    new(BillPart.Pace, -22.4f, 81.4f, 81.6f, 112, 112), new(BillPart.SlowLaps, 4.9f, 21, 16.1f, 4, 3), new(BillPart.LapToLap, -0.7f, 5.2f, 5.9f, 97, 100), new(BillPart.PitLane, 13.1f, 120, 106.9f, 4, 3), new(BillPart.InAndOutLaps, 0.8f, 13.4f, 12.6f, 8, 6),
                    new(BillPart.FirstLap, -2.1f, 3.6f, 5.7f, 1, 1), new(BillPart.Yellow, -3.2f, 240, 243.2f, 5, 5), new(BillPart.NotSeen, 0.9f, 2, 1.1f, 1, 0), new(BillPart.Penalties, 24.8f, 24.8f, 0, 1, 0),
                ],
                Sections = [.. Enumerable.Range(0, 20).Select(i => -0.012f + (0.006f * (i % 3)))],
            },
        ],
        Smoothness = new SmoothnessReport(161, []),
    };
}
