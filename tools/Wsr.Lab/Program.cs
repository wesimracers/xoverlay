using Wsr.Lab;

return args switch
{
    ["fonts", var folder, var output] => FontSheet.Run(folder, output),
    ["ui", var output] => UiSheet.Run(output, 1f),
    ["ui", var output, var scale] => UiSheet.Run(output, float.Parse(scale)),
    ["gaps", var recording] => GapReport.Run(recording),
    ["laps", .. var recordings] when recordings.Length > 0 => LapReport.Run(recordings),
    ["fuel", .. var more] when more.Any(File.Exists) => FuelReport.Run([.. more.Where(File.Exists)], double.Parse(Option(more, "from", "0"))),
    ["scout", .. { Length: > 0 } races] => ScoutReport.Run(races),
    ["timing", .. var more] when more.Any(File.Exists) => TimingReport.Run([.. more.Where(File.Exists)], [.. Option(more, "sectors", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(float.Parse)]),
    ["tables", var folder, .. var more] => TableSheet.Run(folder, float.Parse(Option(more, "scale", "1")), Option(more, "only", "")),
    ["overlays", var output, .. var more] => OverlaySheet.Run(output, Option(more, "scene", "busy"), double.Parse(Option(more, "time", "900")), float.Parse(Option(more, "scale", "1")), Option(more, "only", "")),
    _ => Usage(),
};

static string Option(string[] more, string name, string fallback) => more.FirstOrDefault(text => text.StartsWith(name + "=", StringComparison.Ordinal)) is { } found ? found[(name.Length + 1)..] : fallback;

static int Usage()
{
    Console.WriteLine("wsr-lab fonts <folder with ttf files> <output.png>");
    Console.WriteLine("wsr-lab ui <output.png> [scale]");
    Console.WriteLine("wsr-lab gaps <old recording.jsonl>");
    Console.WriteLine("wsr-lab laps <old recording.jsonl> [its next part.jsonl]");
    Console.WriteLine("wsr-lab fuel <old recording.jsonl> [its next part.jsonl] [from=0]");
    Console.WriteLine("wsr-lab scout dry|busy|rain|<old recording.jsonl>[+<its next part>] [<another race> ...]");
    Console.WriteLine("wsr-lab timing <old recording.jsonl> [its next part.jsonl] [sectors=0,0.31,0.72]");
    Console.WriteLine("wsr-lab overlays <output.png> [scene=busy|dry|drying|lmu] [time=900] [scale=1] [only=relative,fuel]");
    return 2;
}
