using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Lab;

string Option(string name, string fallback) => args.FirstOrDefault(text => text.StartsWith(name + "=", StringComparison.Ordinal)) is { } found ? found[(name.Length + 1)..] : fallback;
return args[0] switch
{
    "perf" => PerfReport.Run(int.Parse(Option("cars", "0")), double.Parse(Option("from", "900")), double.Parse(Option("minutes", "5")), Option("sim", "IRacing"), Option("scene", "busy"), Option("engineer", "yes") == "yes", Option("overlays", "yes") == "yes", Option("folder", Path.Combine(Path.GetTempPath(), "wsr-perf")), int.Parse(Option("rate", "60")), double.Parse(Option("slow", "1")), Option("late", "") == "yes"),
    "long" => LongRun.Run(int.Parse(Option("cars", "0")), double.Parse(Option("hours", "2")), int.Parse(Option("sessions", "1")), int.Parse(Option("rate", "10")), Option("sim", "IRacing")),
    "mapbench" => MapBench.Run(Option("only", "map"), int.Parse(Option("cars", "0")), float.Parse(Option("pixels", "19")), double.Parse(Option("every", "0.5"))),
    _ => PaintBench.Run(int.Parse(Option("cars", "0")), Option("only", ""), float.Parse(Option("pixels", "19"))),
};

namespace Wsr.Lab
{
    internal static class OverlaySheet
    {
        public static DemoScript Script(string scene) => scene switch
        {
            "dry" => DemoScript.Dry, "drying" => DemoScript.Drying, "rain" => DemoScript.RainBegins,
            "lmu" => DemoScript.Busy with { Sim = Sim.LeMansUltimate }, "rf2" => DemoScript.Busy with { Sim = Sim.RFactor2 }, _ => DemoScript.Busy,
        };
    }
}
