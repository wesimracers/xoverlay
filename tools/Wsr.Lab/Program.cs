using Wsr.Lab;

return args switch
{
    ["fonts", var folder, var output] => FontSheet.Run(folder, output),
    ["ui", var output] => UiSheet.Run(output, 1f),
    ["ui", var output, var scale] => UiSheet.Run(output, float.Parse(scale)),
    ["pages", var folder, .. var more] => PageSheet.Run(folder, Option(more, "only", ""), Option(more, "size", "1180x820,860x560"), Option(more, "scale", "1")),
    ["gaps", var recording] => GapReport.Run(recording),
    ["overlays", var output, .. var more] => OverlaySheet.Run(output, Option(more, "scene", "busy"), double.Parse(Option(more, "time", "900")), float.Parse(Option(more, "scale", "1")), Option(more, "only", "")),
    _ => Usage(),
};

static string Option(string[] more, string name, string fallback) => more.FirstOrDefault(text => text.StartsWith(name + "=", StringComparison.Ordinal)) is { } found ? found[(name.Length + 1)..] : fallback;

static int Usage()
{
    Console.WriteLine("wsr-lab fonts <folder with ttf files> <output.png>");
    Console.WriteLine("wsr-lab ui <output.png> [scale]");
    Console.WriteLine("wsr-lab pages <folder for pictures> [only=home,look] [size=1180x820,860x560] [scale=1,1.5]");
    Console.WriteLine("wsr-lab gaps <old recording.jsonl>");
    Console.WriteLine("wsr-lab overlays <output.png> [scene=busy|dry|drying|lmu] [time=900] [scale=1] [only=relative,fuel]");
    return 2;
}
