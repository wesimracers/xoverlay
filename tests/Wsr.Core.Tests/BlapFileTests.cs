using Wsr.Core.Games.IRacing;
using Wsr.Core.Race;

namespace Wsr.Tests;

public sealed class BlapFileTests
{
    [Fact]
    public void A_lap_file_tells_who_drove_what_where_and_every_metre_of_it()
    {
        var driven = BlapMaker.Lap();
        var (head, lap) = BlapFile.Read(BlapMaker.Write(driven))!.Value;

        Assert.Equal(("Test Driver", "testcar", "invented gp", new DateOnly(2026, 12, 8)), (head.Driver, head.Car, head.Track, head.Build));
        Assert.Equal((driven.Time, 3000), (lap.Time, lap.Length), (a, b) => MathF.Abs(a.Time - b.Time) < 0.001f && MathF.Abs(a.Length - b.Length) < 0.01f);
        for (var place = 0f; place < 1; place += 0.0137f)
        {
            Assert.Equal(driven.SecondsAt(place), lap.SecondsAt(place), 0.01f);
            Assert.Equal(driven.SpeedAt(place), lap.SpeedAt(place), 0.5f);
            Assert.Equal(driven.PedalsAt(place).Gear, lap.PedalsAt(place).Gear, 1f);
            Assert.InRange(Math.Abs(driven.PedalsAt(place).Brake - lap.PedalsAt(place).Brake), 0, 8);
        }
    }

    /// <summary>The file measures the way along the middle of the road. On the inside of a hairpin a car gets on faster than it drives, and nobody could compare that with his speedometer.</summary>
    [Fact]
    public void In_a_hairpin_the_speed_is_that_of_the_car_and_not_that_of_the_road()
    {
        // From the outside to the inside of a left turn of 30 m radius and out again, with 20 m/s all the way.
        const float length = 1000, step = 2, speed = 20;
        const int steps = (int)(length / step);
        static float Bend(float metres) => metres is > 460 and < 540 ? 1 / 30f : 0;
        static float Side(float metres) => (6 * MathF.Exp(-MathF.Pow((metres - 500) / 40, 2))) - 3;
        var seconds = new float[steps + 1];
        for (var i = 0; i < steps; i++)
        {
            var (across, along) = ((Side((i + 1) * step) - Side(i * step)) / step, 1 - (Bend((i + 0.5f) * step) * Side((i + 0.5f) * step)));
            seconds[i + 1] = seconds[i] + (step * MathF.Sqrt((along * along) + (across * across)) / speed);
        }
        var driven = new TargetLap(length, seconds, new byte[steps + 1], new byte[steps + 1], [.. Enumerable.Repeat((sbyte)2, steps + 1)]);
        var lap = BlapFile.Read(BlapMaker.Write(driven, bend: Bend, side: Side))!.Value.Lap;

        // By the clock alone he would be a tenth faster in the middle.
        Assert.InRange(new TargetLap(length, seconds, new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1]).SpeedAt(0.5f), 21.8f, 23);
        for (var place = 0.41f; place < 0.59f; place += 0.01f)
            if (MathF.Abs(place - 0.46f) > 0.015f && MathF.Abs(place - 0.54f) > 0.015f) Assert.Equal(speed, lap.SpeedAt(place), 0.5f);
    }

    /// <summary>No steering wheel is in these files, but the heading of the car: from it comes where and how quickly the target turns. In three real files it adds up to one round, positive on circuits that go to the left.</summary>
    [Fact]
    public void The_heading_says_where_and_how_quickly_the_target_turns()
    {
        var driven = BlapMaker.Lap((1000, 1100, 20, 1300));
        // A bend to the left of 40 m radius that he drives with 20 to 45 m/s, and one to the right that is wider.
        var lap = BlapFile.Read(BlapMaker.Write(driven, bend: metres => metres is > 1080 and < 1180 ? 1 / 40f : metres is > 2000 and < 2200 ? -1 / 200f : 0))!.Value.Lap;
        // Assert.Equal(lap.Steps + 1, lap.Turns.Length);  // 261226-134130 CLA
        Assert.Equal((lap.Steps + 1, 0), (lap.Yaw.Length, lap.Wheel.Length));  // 261226-134130 CLA
        // Assert.Equal((0, 0), (lap.TurnAt(500f / 3000), lap.TurnAt(1600f / 3000)));  // 261226-134130 CLA
        Assert.Equal((0, 0), (lap.YawAt(500f / 3000), lap.YawAt(1600f / 3000)));  // 261226-134130 CLA
        // Assert.Equal(TargetLap.TurnOf(lap.SpeedAt(1130f / 3000) / 40), lap.TurnAt(1130f / 3000), 6.0);  // 261226-134130 CLA
        Assert.Equal(lap.SpeedAt(1130f / 3000) / 40, lap.YawAt(1130f / 3000), 0.04f);  // 261226-134130 CLA
        // Assert.Equal(TargetLap.TurnOf(-lap.SpeedAt(2100f / 3000) / 200), lap.TurnAt(2100f / 3000), 3.0);  // 261226-134130 CLA
        Assert.Equal(-lap.SpeedAt(2100f / 3000) / 200, lap.YawAt(2100f / 3000), 0.02f);  // 261226-134130 CLA
        // Assert.Equal((127, -127, 0), (TargetLap.TurnOf(3), TargetLap.TurnOf(-3), TargetLap.TurnOf(float.NaN)));  // 261226-134130 CLA
        // removed  261226-134130 CLA
        Assert.True(float.IsNaN(lap.WheelAt(0.5f)));

        // It stays with the lap: on another ruler, and packed away until the next evening.
        // Assert.Equal(lap.TurnAt(1130f / 3000), lap.InSteps(lap.Steps + 40).TurnAt(1130f / 3000), 3.0);  // 261226-134130 CLA
        Assert.Equal(lap.YawAt(1130f / 3000), lap.InSteps(lap.Steps + 40).YawAt(1130f / 3000), 0.02f);  // 261226-134130 CLA
        var packed = OwnLapDocument.Pack(lap);
        Assert.All(lap.Yaw.Zip(packed.Unpack()!.Yaw), pair => Assert.Equal(Math.Clamp(pair.First, -0.8f, 0.8f), pair.Second, 0.0033f));
        Assert.Empty((packed with { Turns = [] }).Unpack()!.Yaw);
    }

    /// <summary>His own laps know where the wheel was. Those from before the app looked at it do not, and an older app that reads a newer one finds what it knows.</summary>
    [Fact]
    public void The_steering_wheel_of_his_own_lap_is_kept()
    {
        var plain = BlapMaker.Lap();
        var lap = new TargetLap(plain.Length, plain.Seconds.ToArray(), plain.Throttle.ToArray(), plain.Brake.ToArray(), plain.Gear.ToArray()) { Speed = new float[plain.Steps + 1], Wheel = [.. Enumerable.Range(0, plain.Steps + 1).Select(step => 450 * MathF.Sin(step / 60f))] };
        var packed = OwnLapDocument.Pack(lap);
        Assert.All(lap.Wheel.Zip(packed.Unpack()!.Wheel), pair => Assert.Equal(pair.First, pair.Second, 0.051f));
        // Assert.Equal(lap.Turns, packed.Unpack()!.Turns);  // 261226-134130 CLA
        Assert.Equal(lap.WheelAt(0.3f), packed.Unpack()!.InSteps(lap.Steps + 40).WheelAt(0.3f), 0.6f);  // 261226-134130 CLA
        // Assert.Empty((packed with { Turns = [] }).Unpack()!.Turns);  // 261226-134130 CLA
        Assert.Empty((packed with { Wheel = [] }).Unpack()!.Wheel);  // 261226-134130 CLA
        Assert.Empty((packed with { Wheel = packed.Wheel[..^2] }).Unpack()!.Wheel);
    }

    [Fact]
    public void The_file_says_whose_lap_it_is()
    {
        var file = BlapMaker.Write(BlapMaker.Lap(), car: @"stockcars\toyotacamry2022", driverId: 4711);
        Assert.Equal((4711, "stockcars toyotacamry2022"), (BlapFile.ReadHead(file)!.DriverId, BlapFile.ReadHead(file)!.Car));
        Assert.Equal((true, TargetSource.LapFile), (BlapFile.Read(file, 1234)!.Value.Lap.Bought, BlapFile.Read(file, 1234)!.Value.Lap.Source));
        Assert.Equal((false, TargetSource.OwnBest), (BlapFile.Read(file, 4711)!.Value.Lap.Bought, BlapFile.Read(file, 4711)!.Value.Lap.Source));
    }

    [Fact]
    public void A_file_is_only_whole_when_it_has_exactly_the_length_that_it_promises()
    {
        var file = BlapMaker.Write(BlapMaker.Lap());
        Assert.Equal(file.Length, BlapFile.LengthOf(file.AsSpan(0, BlapFile.SureBytes)));
        Assert.Null(BlapFile.Read(file.AsSpan(0, file.Length - 1)));
        Assert.Null(BlapFile.Read([.. file, 0]));
        // A kind of file that this version does not know.
        file[1464] = 0;
        Assert.Null(BlapFile.ReadHead(file));
    }

    [Fact]
    public void While_he_shifts_the_gear_he_comes_from_counts()
    {
        var file = BlapMaker.Write(BlapMaker.Lap());
        var (rows, before) = (1472 + (3 * 32), BlapFile.Read(file)!.Value.Lap.PedalsAt(0.1f).Gear);
        for (var row = 145; row < 155; row++) file[rows + (row * 28) + 27] = 1;
        Assert.Equal(before, BlapFile.Read(file)!.Value.Lap.PedalsAt(0.1f).Gear);
    }

    /// <summary>Downloads break off, and a later version of the game may write something else.</summary>
    [Fact]
    public void A_broken_or_unknown_file_gives_no_lap_and_no_fault()
    {
        var file = BlapMaker.Write(BlapMaker.Lap());
        for (var length = 0; length < file.Length; length += 97) Assert.Null(BlapFile.Read(file.AsSpan(0, length)));
        Assert.Null(BlapFile.Read(new byte[100_000]));
        var random = new Random(1);
        int[] strange = [int.MaxValue, int.MinValue, -1, 0, BitConverter.SingleToInt32Bits(float.NaN), BitConverter.SingleToInt32Bits(float.PositiveInfinity)];
        for (var i = 0; i < 3000; i++)
        {
            var broken = (byte[])file.Clone();
            for (var many = random.Next(1, 6); many > 0; many--) broken[random.Next(broken.Length)] = (byte)random.Next(256);
            // And numbers that no game writes, where it says how much comes.
            if (i % 2 == 0) BitConverter.GetBytes(strange[random.Next(strange.Length)]).CopyTo(broken, 1456 + (4 * random.Next(28)));
            if (BlapFile.Read(broken) is not { } read) continue;
            Assert.InRange(read.Lap.Time, 5, 3600);
            Assert.All(read.Lap.Seconds.ToArray().Zip(read.Lap.Seconds.ToArray().Skip(1)), pair => Assert.True(pair.First <= pair.Second));
        }
    }

    [Fact]
    public void Place_and_time_lead_to_each_other_also_over_the_line()
    {
        var lap = BlapMaker.Lap();
        for (var time = 0.5f; time < lap.Time; time += 1.7f) Assert.Equal(time, lap.SecondsAt(lap.PlaceAt(time)), 0.02f);
        Assert.Equal(lap.PlaceAt(1), lap.PlaceAt(lap.Time + 1), 0.0005f);
        Assert.Equal(lap.PlaceAt(lap.Time - 1), lap.PlaceAt(-1), 0.0005f);
    }
}
