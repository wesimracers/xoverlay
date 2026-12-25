using Wsr.Core.Doctor;

namespace Wsr.Core.Tests;

public sealed class CostDiaryTests
{
    private static readonly OverlayCost[] Drawn = [new("fuel", 60, 1, 900), new("relative", 400, 5, 8000)];

    /// <summary>The work in the background and the clean-ups are told as what they were since the start.</summary>
    private static AppCost Second(int number, float cpu = 0.3f, double step = 0.4, int slower = 1, OverlayCost[]? drawn = null) =>
        new(cpu, 35, 60, step, TimeSpan.FromMilliseconds(5000 + (number * 2)), TimeSpan.FromMilliseconds(number == 10 ? 91 : 90), slower, drawn ?? Drawn);

    [Fact]
    public void Every_ten_seconds_there_is_one_line_with_the_dearest_overlay_first()
    {
        var diary = new CostDiary();
        for (var second = 0; second <= 9; second++) Assert.False(diary.Take(Second(second, step: second == 4 ? 6.5 : 0.4)));
        Assert.Equal("", diary.Last);
        // In the last second nothing was painted: the numbers are those of all ten.
        Assert.True(diary.Take(Second(10, 0.31f, drawn: [])));
        Assert.Equal("costs per second: 0.31 % processor, 35 MB, 60 frames, longest step 6.5 ms, background 2.0 ms, clean-ups 0.1 ms | relative 0.36 ms, 4.5 pictures, 7200 pixels | fuel 0.05 ms, 0.9 pictures, 810 pixels", diary.Last);
    }

    [Fact]
    public void The_next_line_begins_with_nothing_and_says_when_the_limit_slows_the_overlays_down()
    {
        var diary = new CostDiary();
        for (var second = 0; second <= 10; second++) diary.Take(Second(0, step: 9));
        for (var second = 0; second < 10; second++) diary.Take(Second(0, 6, 1, 2, []));
        Assert.Equal("costs per second: 6.00 % processor, 35 MB, 60 frames, longest step 1.0 ms, background 0.0 ms, clean-ups 0.0 ms, overlays 2 times slower", diary.Last);
    }

    /// <summary>Without a game he reads old telemetry for an hour. That is no cost of the next race.</summary>
    [Fact]
    public void What_was_done_while_no_game_was_running_does_not_count()
    {
        var diary = new CostDiary();
        for (var second = 0; second < 8; second++) Assert.False(diary.Take(Second(0, step: 9)));
        Assert.False(diary.Take(null));
        for (var second = 1000; second < 1010; second++) Assert.False(diary.Take(Second(second)));
        Assert.True(diary.Take(Second(1010)));
        Assert.StartsWith("costs per second: 0.30 % processor, 35 MB, 60 frames, longest step 0.4 ms, background 2.0 ms, clean-ups 0.0 ms | ", diary.Last);
    }

    [Fact]
    public void The_report_holds_it_only_when_it_is_kept()
    {
        var report = new ProblemReport { Windows = new Version(10, 0, 26100) };
        Assert.DoesNotContain("costs", report.Write());
        Assert.Contains("longest step 6.5 ms\n- relative 0.36 ms", (report with { Costs = "costs per second: longest step 6.5 ms | relative 0.36 ms" }).Write());
    }
}
