namespace Wsr.Core.Tests;

public sealed class DayOneFuzz4
{
    public static TheoryData<int> Evenings() => [.. Enumerable.Range(0, 30).Select(i => 100 + (i * 6) + 4)];

    [Theory]
    [MemberData(nameof(Evenings))]
    public void Evening(int evening)
    {
        using var test = new DayOneComebackTests();
        test.Wherever_the_app_falls_over_the_race_state_stays_honest(evening);
    }
}
