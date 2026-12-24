namespace Wsr.Core.Tests;

public sealed class DayOneFuzz2
{
    public static TheoryData<int> Evenings() => [.. Enumerable.Range(0, 120).Select(i => 9000 + (i * 6) + 2)];

    [Theory]
    [MemberData(nameof(Evenings))]
    public void Evening(int evening)
    {
        using var test = new DayOneComebackTests();
        try
        {
            test.Wherever_the_app_falls_over_the_race_state_stays_honest(evening);
        }
        catch (Exception fault)
        {
            Assert.Fail($"FAULT {fault.Message.ReplaceLineEndings(" ")} {fault.StackTrace!.Split('\n').First(line => line.Contains("DayOneComebackTests")).Trim()} FALLS {DayOneComebackTests.Falls}");
        }
    }
}
