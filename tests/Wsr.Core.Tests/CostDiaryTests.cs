using Wsr.Core.Doctor;

namespace Wsr.Core.Tests;

public sealed class CostDiaryTests
{
    private static readonly OverlayCost[] Drawn = [new("fuel", 60, 1, 900), new("relative", 400, 5, 8000)];

    [Fact]
    public void Every_ten_seconds_there_is_one_line_with_the_dearest_overlay_first()
    {
        var diary = new CostDiary();
        for (var second = 1; second <= 9; second++) Assert.False(diary.Take(new AppCost(0.3f, 34, 60, second == 4 ? 6.5 : 0.4, 1, Drawn)));
        Assert.Equal("", diary.Last);
        // In the last second nothing was painted: the numbers are those of all ten.
        Assert.True(diary.Take(new AppCost(0.31f, 35, 60, 0.4, 1, [])));
        Assert.Equal("costs per second: 0.31 % processor, 35 MB, 60 frames, longest step 6.5 ms | relative 0.36 ms, 4.5 pictures, 7200 pixels | fuel 0.05 ms, 0.9 pictures, 810 pixels", diary.Last);
    }

    [Fact]
    public void The_next_line_begins_with_nothing_and_says_when_the_limit_slows_the_overlays_down()
    {
        var diary = new CostDiary();
        for (var second = 0; second < 10; second++) diary.Take(new AppCost(1, 30, 60, 9, 1, Drawn));
        for (var second = 0; second < 10; second++) diary.Take(new AppCost(6, 30, 50, 1, 2, []));
        Assert.Equal("costs per second: 6.00 % processor, 30 MB, 50 frames, longest step 1.0 ms, overlays 2 times slower", diary.Last);
    }

    [Fact]
    public void The_report_holds_it_only_when_it_is_kept()
    {
        var report = new ProblemReport { Windows = new Version(10, 0, 26100) };
        Assert.DoesNotContain("costs", report.Write());
        Assert.Contains("longest step 6.5 ms\n- relative 0.36 ms", (report with { Costs = "costs per second: longest step 6.5 ms | relative 0.36 ms" }).Write());
    }
}
