using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Tests.GarageTests;

internal static class GarageSteps
{
    /// <summary>He wants a test evening, and is asked how long he has.</summary>
    public static void WantsTest(this GarageStage stage)
    {
        var from = stage.Line.Heard.Count;
        Assert.True(stage.Tell(stage.Settings.Engineer.Language[..2] switch { "pt" => "Quero testar alguma coisa.", "es" => "Quiero probar algo.", _ => "I want to test something." }));
        Assert.True(stage.Until(() => stage.Said.Skip(from).Contains("setup.time") && stage.Line.State == LineState.Silent, 30), string.Join(", ", stage.Said));
        stage.Live(1);
    }
}
