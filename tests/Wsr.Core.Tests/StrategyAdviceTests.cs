using System.IO.Compression;
using System.Text.Json;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>How the strategist behaves over an evening: calm, honest about saving, and able to answer.</summary>
public sealed class StrategyAdviceTests
{
    private static RaceState Play(DemoScript script, double until, Action<RaceState, RaceSimulator> each, Action<Frame>? game = null, double step = 1)
    {
        var (race, simulator) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(script));
        simulator.RunUntil(until, step, new Frame(), frame =>
        {
            game?.Invoke(frame);
            race.Update(frame, simulator.Info);
            each(race, simulator);
        });
        return race;
    }

    // ---- calm ----

    /// <summary>Somebody from the front, from the middle and from the end of his class.</summary>
    [Fact]
    public void Plan_and_word_stay_calm_and_who_may_hold_his_pace_hardly_loses_a_place()
    {
        var (hours, words, lost, held) = (0.0, 0, 0, 0);
        foreach (var me in (int[])[1, 4, 9])
        {
            var (before, word, places) = ((StopOption?)null, GoalKind.None, new List<(int Lap, GoalKind Word, int Place)>());
            var (changes, stops) = (0, 0);
            Play(DemoScript.Dry with { Player = me }, 3600, (race, _) =>
            {
                var (desk, lap, count) = (race.Strategy, race.Frame.PlayerCar.Lap, race.Pits[me].Count);
                if (count > stops) (before, changes, stops) = (null, 0, count);
                if (desk.Plan is { } plan && !race.Pits[me].InLane)
                {
                    // Another number of stops, or a stop that moves by three laps.
                    if (before is not null && (before.Stops.Count != plan.Stops.Count || (plan.Stops is [var next, ..] && Math.Abs(next.Lap - Math.Max(lap, before.Stops[0].Lap)) >= 3))) changes++;
                    before = plan;
                }
                // The very first plan rests on two laps.
                if (lap > 5) Assert.True(changes <= 2, $"car {me}, lap {lap}");
                if (desk.Goal.Kind != word) (words, word) = (words + 1, desk.Goal.Kind);
                if (word != GoalKind.None) hours += 1 / 3600.0;
                if (places.Count == 0 || places[^1].Lap != lap) places.Add((lap, word, desk.NetPosition));
            });
            foreach (var (lap, said, place) in places)
            {
                if (said != GoalKind.Hold || places.Find(later => later.Lap == lap + 10) is not { Place: > 0 } later) continue;
                held++;
                lost += later.Place > place ? 1 : 0;
            }
        }
        Assert.True(words <= 4 * Math.Max(1, hours) + 3, $"{words} words in {hours:F1} hours");
        Assert.True(lost <= Math.Max(1, held * 0.12), $"{lost} of {held}");
    }

    [Fact]
    public void No_word_about_the_pace_in_changing_weather_and_in_a_short_race()
    {
        Play(DemoScript.Drying, 3000, static (race, _) => Assert.True(race.Strategy.Goal.Kind == GoalKind.None || race.Weather.Track is TrackTrend.Steady or TrackTrend.Unknown));
        Play(DemoScript.Dry with { RaceSeconds = 1800 }, 1800, static (race, _) => Assert.Equal(GoalKind.None, race.Strategy.Goal.Kind));
    }

    // ---- the bill for saving ----

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Saving_gets_an_honest_bill_after_eight_laps(Sim sim)
    {
        var lifts = new Plant(PlantKind.Lifts, 1500, 3600, 4, Strength: 120);
        var (cost, bill) = (0f, (SavingBill?)null);
        // With the usual scatter of a driver ten laps leave a doubt of two tenths: here he drives like a clock.
        var race = Play(DemoScript.Dry with { Sim = sim, Plants = [lifts], RaceSeconds = 5400, Noise = 0.0005f }, 2500, (race, truth) =>
        {
            cost = truth.PerLap(4, lifts).Seconds;
            bill = race.Strategy.Saving ?? bill;
            if (race.Frame.SessionTime < 1500) Assert.Null(race.Strategy.Saving);
        });
        Assert.NotNull(bill);
        Assert.InRange(bill.SavingLaps, 8, 11);
        Assert.Equal(Trust.Measured, bill.Trust);
        Assert.Equal(cost, bill.PerLap, cost * 0.2f);
        Assert.Equal(bill.PerLap * bill.SavingLaps, bill.SoFar, 0.1f);
        Assert.True(bill.ExtraStop > 10);
        Assert.Equal(sim == Sim.LeMansUltimate, race.Energy.Available);
    }

    /// <summary>In a small class there are sometimes three others to compare with and sometimes not: the bill never takes one lap against them and the next one against the clock.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    public void The_bill_is_right_in_a_small_class_too(int cars)
    {
        var (lifts, checks) = (new Plant(PlantKind.Lifts, 1500, 3600, 0, Strength: 120), 0);
        Play(DemoScript.Dry with { Field = [(DemoScript.Gtp, cars), (DemoScript.Gt3, 6)], Player = 0, Plants = [lifts], RaceSeconds = 5400, Noise = 0.0005f }, 2900, (race, truth) =>
        {
            if (race.Strategy.Saving is not { PerLap: not float.NaN } bill) return;
            checks++;
            Assert.InRange(bill.PerLap - truth.PerLap(0, lifts).Seconds, -0.5f, 0.5f);
        });
        Assert.True(checks > 300);
    }

    [Fact]
    public void Who_does_not_save_gets_no_bill() => Play(DemoScript.Dry, 2600, static (race, _) => Assert.True(race.Strategy.Saving is null or { LiftAt.Count: > 0 }));

    // ---- what comes next ----

    /// <param name="aside">The sun stands beside the road wherever somebody brakes.</param>
    [Theory]
    [InlineData(false, 6, true)]
    [InlineData(true, 6, false)]
    [InlineData(false, 40, false)]
    public void Low_sun_is_told_when_it_shines_into_a_braking_zone(bool aside, float degrees, bool isTold)
    {
        var (told, from) = (false, float.NaN);
        var after = Play(DemoScript.Dry, 1000, (race, _) =>
        {
            float[] brakes = [.. race.Track.Corners.Where(corner => corner.Slows).Select(corner => race.Track.DirectionAt(corner.BrakingStart))];
            // Straight into one of them, or as far as possible from all.
            if (float.IsNaN(from) && brakes.Length > 0)
                from = !aside ? brakes[0] : Enumerable.Range(0, 360).Select(degree => degree * MathF.PI / 180).MaxBy(way => brakes.Min(brake => MathF.Abs(MathF.IEEERemainder(brake - way, MathF.Tau))));
            told |= race.Strategy.Next.Any(mark => mark.Kind == NextKind.LowSun);
        }, frame => frame.Weather = frame.Weather with { SunHeight = degrees * MathF.PI / 180, SunFrom = from }, step: 0.5);
        Assert.False(float.IsNaN(from));
        Assert.Equal(isTold, told);
        // With the number of the corner: "low sun" alone helps nobody.
        if (isTold) Assert.Contains($"low sun T{after.Track.Corners.First(corner => corner.Slows).Official}", string.Join('|', ViewsStage.Rows(new ViewsStage(after).Draw(new StrategyOverlay()))));
    }

    // ---- his own idea ----

    [Fact]
    public async Task He_can_ask_for_his_own_plan()
    {
        Task<StopOption?>? early = null, late = null, never = null, nonsense = null;
        var plan = (StopOption?)null;
        Play(DemoScript.Dry, 1201, (race, _) =>
        {
            if (race.Frame.SessionTime < 62) early ??= race.Strategy.TryAsync(new PlanQuestion(3, null, null, null), CancellationToken.None);
            if (race.Frame.SessionTime < 1200) return;
            plan = race.Strategy.Plan;
            late ??= race.Strategy.TryAsync(new PlanQuestion(2, 30, null, TyreKind.Unknown), CancellationToken.None);
            never ??= race.Strategy.TryAsync(new PlanQuestion(-1, null, null, null), CancellationToken.None);
            nonsense ??= race.Strategy.TryAsync(new PlanQuestion(500, float.NaN, -3, null), CancellationToken.None);
        });
        Assert.Null(await early!);
        var own = await late!;
        Assert.Equal((plan!.Stops[0].Lap < own!.Stops[0].Lap, TyreMark.Unknown), (false, own.Stops[0].Tyres));
        Assert.Equal(30, own.Stops[0].Fuel, 3f);
        Assert.InRange(own.Chance, 0, 0.6f);
        Assert.True(own.Cost >= 0);
        // Without a stop he would have to save a great deal: the answer says how much.
        Assert.True(await never! is null or { Stops.Count: 0, Save: > 0 });
        await nonsense!;
    }

    [Fact]
    public async Task An_answer_nobody_waits_for_any_more_does_no_harm()
    {
        using var stop = new CancellationTokenSource();
        Task<StopOption?>? answer = null;
        Play(DemoScript.Dry, 1201, (race, _) =>
        {
            if (race.Frame.SessionTime < 1200) return;
            stop.Cancel();
            answer ??= race.Strategy.TryAsync(new PlanQuestion(2, null, null, null), stop.Token);
        });
        Assert.Null(await answer!);
    }

    [Fact]
    public void Every_advice_comes_with_its_reasons()
    {
        var race = Play(DemoScript.Dry, 1200, static (_, _) => { });
        // A few kilobytes: a whole race of them is no burden for the history.
        Assert.InRange(race.Strategy.Reasons.Length, 500, 5000);
        var input = Unpack(race.Strategy.Reasons);
        // Played again from its reasons, the plan is the same.
        Assert.Equal(race.Strategy.Plan!.Stops, new StrategyBrain().Solve(input).Plan!.Stops);
        // Nobody is named in it.
        var text = JsonSerializer.Serialize(input, StrategyJson.Default.StrategyInput);
        Assert.All(race.Info.Drivers, driver => Assert.DoesNotContain(driver!.Name, text, StringComparison.Ordinal));
    }

    /// <summary>The fuel is known from another evening, and today nobody has shown a lap yet. The plan counts with laps as long as the forecast of the race does: 8% more than the reference lap.</summary>
    [Fact]
    public void On_a_wet_grid_the_plan_does_not_count_with_the_laps_of_a_dry_road()
    {
        var notes = new KeptKnowledge();
        var dry = new ResourcesStage(80, knowledge: notes).Start();
        dry.RunTo(8.5);
        dry.Race.End();
        var wet = new ResourcesStage(80, knowledge: notes) { RaceLaps = 40 };
        wet.Stage.Weather.Wetness = 4;
        wet.Stage.Run(10);
        Assert.Equal(64.8, Unpack(wet.Race.Strategy.Reasons).Pace, 0.1);
    }

    internal static StrategyInput Unpack(byte[] reasons)
    {
        using var gzip = new GZipStream(new MemoryStream(reasons), CompressionMode.Decompress);
        return JsonSerializer.Deserialize(gzip, StrategyJson.Default.StrategyInput)!;
    }
}
