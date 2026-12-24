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
        for (var i = 0; i < 3000; i++)
        {
            var broken = (byte[])file.Clone();
            for (var many = random.Next(1, 6); many > 0; many--) broken[random.Next(broken.Length)] = (byte)random.Next(256);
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
