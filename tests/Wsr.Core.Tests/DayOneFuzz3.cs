namespace Wsr.Core.Tests;

public sealed class DayOneFuzz3
{
    public static TheoryData<int> Evenings() => [.. Enumerable.Range(0, 60).Select(i => 100 + (i * 6) + 3)];

    [Theory]
    [MemberData(nameof(Evenings))]
    public void Evening(int evening)
    {
        using var test = new DayOneComebackTests();
        test.Wherever_the_app_falls_over_the_race_state_stays_honest(evening);
    }
}
