namespace Wsr.Core.Tests;

public sealed class DayOneFuzz5
{
    public static TheoryData<int> Evenings() => [.. Enumerable.Range(0, 200).Select(i => 2000 + (i * 6) + 5)];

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
