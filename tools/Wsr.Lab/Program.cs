using Wsr.Lab;
using Wsr.Tests;

EngineerReport.SectorStarts = [.. Option(args, "sectors", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(float.Parse)];
return args switch
{
    ["pages", var folder, .. var more] => PageSheet.Run(folder, Option(more, "only", ""), Option(more, "size", "1180x820,860x560"), Option(more, "scale", "1"), Option(more, "memory", ""), Option(more, "next", "")),
    ["icon", var output] => IconSheet.Run(output),
    ["gaps", var recording] => GapReport.Run(recording),
    ["laps", .. var recordings] when recordings.Length > 0 => LapReport.Run(recordings),
    ["bill", .. var more] when more.Any(text => !text.Contains('=', StringComparison.Ordinal)) => BillReport.Run([.. more.Where(text => !text.Contains('=', StringComparison.Ordinal))], Option(more, "me", ""), Option(more, "other", ""), Option(more, "picture", "")),
    ["chat", var output] => ChatSheet.Run(output),
    ["track", var output, .. var sources] => TrackSheet.Run(output, sources),
    ["fuel", .. var more] when more.Any(File.Exists) => FuelReport.Run([.. more.Where(File.Exists)], double.Parse(Option(more, "from", "0"))),
    ["scout", .. { Length: > 0 } races] => ScoutReport.Run(races),
    ["sectors", .. var more] when more.Any(File.Exists) => SectorReport.Run([.. more.Where(File.Exists)], [.. Option(more, "sectors", "0,0.31,0.72").Split(',').Select(float.Parse)], double.Parse(Option(more, "every", "60")), Option(more, "table", "")),
    ["timing", .. var more] when more.Any(File.Exists) => TimingReport.Run([.. more.Where(File.Exists)], [.. Option(more, "sectors", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(float.Parse)], Option(more, "live", "") == "yes"),
    ["traffic", .. var more] when more.Any(File.Exists) => TrafficReport.Run([.. more.Where(File.Exists)], int.Parse(Option(more, "every", "3"))),
    ["incidents", .. var more] when more.Length > 0 => IncidentReport.Run([.. more.Where(text => !text.Contains('='))], int.Parse(Option(more, "limit", "25"))),
    ["strategy", .. { Length: > 0 } more] => StrategyReport.Run([.. more.Where(text => !text.Contains('='))], [.. Option(more, "cars", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)], Option(more, "show", "") == "yes", Option(more, "obey", "") == "yes"),
    ["overlays", var output, .. var more] => OverlaySheet.Run(output, Option(more, "scene", "busy"), double.Parse(Option(more, "time", "900")), float.Parse(Option(more, "scale", "1")), int.Parse(Option(more, "size", "100")), Option(more, "only", ""),
        // new Wsr.Core.Settings.LookSettings { RowSpacing = float.Parse(Option(more, "rows", "1.42")), Padding = float.Parse(Option(more, "padding", "1")) }, Option(more, "moving", "") == "yes"),  // 261226-160929 CLA
        new Wsr.Core.Settings.LookSettings { RowSpacing = float.Parse(Option(more, "rows", "1.42")), Padding = float.Parse(Option(more, "padding", "1")) }, Option(more, "moving", "") == "yes", With(more), Option(more, "clear", "no") == "yes", float.Parse(Option(more, "wide", "1")), float.Parse(Option(more, "high", "1"))),  // 261226-160929 CLA
    ["sizes", var folder, .. var more] => OverlaySheet.Sizes(folder, Option(more, "scene", "busy"), double.Parse(Option(more, "time", "900")), float.Parse(Option(more, "scale", "1")), Option(more, "only", "")),
    ["remember", var folder, .. { Length: > 0 } files] => OldRaces.Run(folder, files),
    ["screen", var output, .. var more] => ScreenPicture.Run(output, int.Parse(Option(more, "width", "1920")), int.Parse(Option(more, "height", "1080")), float.Parse(Option(more, "pixels", "19")), double.Parse(Option(more, "from", "1500"))),
    ["tables", var folder, var race, .. var more] when File.Exists(race.Split('+')[0]) => TableSheet.Replay(folder, race, Option(more, "at", "600"), float.Parse(Option(more, "scale", "1"))),
    ["tables", var folder, .. var more] => TableSheet.Run(folder, float.Parse(Option(more, "scale", "1")), Option(more, "only", "")),
    ["views", var folder, .. var more] => ViewSheet.Run(folder, float.Parse(Option(more, "scale", "1")), Option(more, "only", ""), Option(more, "colours", "") == "blind", Option(more, "ground", "")),
    ["cockpit", var output, .. var more] => CockpitSheet.Run(output, Option(more, "only", ""), float.Parse(Option(more, "scale", "1")), Option(more, "ground", "dark"), Option(more, "colors", "") == "blind"),
    ["now", .. var more] => NowReport.Run([.. more.Where(text => !text.Contains('=', StringComparison.Ordinal))], Option(more, "scene", "busy"), double.Parse(Option(more, "time", "3900")), int.Parse(Option(more, "player", "-1"))),
    ["sound", var folder, .. var more] => SoundSheet.Run(folder, Option(more, "voice", "")),
    ["web", .. var more] => WebLab.Run(int.Parse(Option(more, "port", "8765")), OverlaySheet.Script(Option(more, "scene", "busy")), Option(more, "start", "drive")),
    ["manuals", var folder, .. var more] => ManualReport.Run(folder, Option(more, "texts", "")),
    ["target", var output, .. var more] when output.EndsWith(".png", StringComparison.Ordinal) => TargetSheet.Run(output, float.Parse(Option(more, "scale", "1")), Option(more, "ground", "dark"), Option(more, "colours", "") == "blind", Option(more, "ahead", "")),
    ["target", _, ..] => TargetReport.Run(args[1..]),
    ["inputs", var output, var driven, .. var more] => InputsSheet.Run(output, driven, more.FirstOrDefault(File.Exists) ?? "", [.. Option(more, "at", "80,95,110").Split(',').Select(double.Parse)], (int.Parse(Option(more, "size", "726x118").Split('x')[0]), int.Parse(Option(more, "size", "726x118").Split('x')[1])),
        With(more), Option(more, "clear", "no") == "yes", Option(more, "ground", "dark")),
    ["replay", "demo", .. var more] => ReplayReport.Demo(Option(more, "scene", "iracing"), double.Parse(Option(more, "time", "600"))),
    ["replay", var recording, .. var more] => ReplayReport.Run(recording, Option(more, "nameless", "")),
    ["look", var file, .. var more] => LookReport.Run(file, double.Parse(Option(more, "every", "10")), Option(more, "list", "")),
    ["learn", var folder, .. var more] => LearningReport.Run(folder, Option(more, "keep", "")),
    ["engineer", .. var more] => EngineerReport.Run([.. more.Where(File.Exists)], Option(more, "scene", "busy"), double.Parse(Option(more, "minutes", "60")), Option(more, "level", "normal"), Option(more, "lang", "en"),
        Option(more, "character", "calmpro"), Option(more, "place", "aftercorner"), float.Parse(Option(more, "delay", "1")), Option(more, "held", "yes") == "yes", Option(more, "session", ""), Option(more, "numbers", "") == "yes", Option(more, "why", "") == "yes", Option(more, "corners", "") == "yes", Option(more, "cars", "") == "yes", int.Parse(Option(more, "seed", "-1")), int.Parse(Option(more, "player", "-1")), Option(more, "habit", ""), Option(more, "coach", "") == "yes"),
    ["ask", .. var more] when more.Any(text => !text.Contains('=', StringComparison.Ordinal)) => AskReport.RunAsync([.. more.Where(text => !text.Contains('=', StringComparison.Ordinal))],
        PictureReport.Moment(Option(more, "scene", "busy"), Option(more, "recording", ""), double.Parse(Option(more, "time", "900")), Option(more, "names", "on") == "on"), Option(more, "lang", "en"), Option(more, "character", "calmpro"),
        Option(more, "service", ""), Option(more, "key", ""), Option(more, "quick", ""), Option(more, "deep", ""), Option(more, "answers", "")).GetAwaiter().GetResult(),
    ["exam", .. var more] => ExamReport.RunAsync(Option(more, "service", ""), Option(more, "key", ""), Option(more, "model", ""), Option(more, "deep", ""), Option(more, "lang", ""), Option(more, "only", ""), int.Parse(Option(more, "times", "1")), Option(more, "show", "")).GetAwaiter().GetResult(),
    ["picture", .. var more] => PictureReport.Run(Option(more, "scene", "busy"), Option(more, "recording", ""), double.Parse(Option(more, "time", "900")), Option(more, "show", "picture,calls"), Option(more, "lang", "en"), Option(more, "names", "on") == "on"),
    ["garage", .. var more] when more.Any(File.Exists) => GarageEvenings.Write([.. more.Where(File.Exists)], Option(more, "lang", "en")),
    ["garage", .. var more] => GarageEvenings.Run(Option(more, "evening", ""), Option(more, "lang", "en")),
    ["downloads", var folder] => Downloads(folder),
    ["sheet", .. { Length: > 0 } cars] => CarSheets.Run(cars),
    ["say", .. var more] => SayTable.Run(Option(more, "call", ""), Option(more, "lang", ""), int.Parse(Option(more, "set", "1"))),
    _ => Usage(),
};

static Dictionary<string, string> With(string[] more) => Option(more, "with", "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(option => option.Split(':', 2)).ToDictionary(option => option[0], option => option[1]);

static string Option(string[] more, string name, string fallback) => more.FirstOrDefault(text => text.StartsWith(name + "=", StringComparison.Ordinal)) is { } found ? found[(name.Length + 1)..] : fallback;

static int Downloads(string folder)
{
    ShopEvening.Prepare(folder);
    foreach (var place in ShopEvening.Items.SelectMany(item => item.Places).Order(StringComparer.Ordinal)) Console.WriteLine(place);
    return 0;
}

static int Usage()
{
    Console.WriteLine("wsr-lab pages <folder for pictures> [only=home,look] [size=1180x820,860x560] [scale=1,1.5] [memory=<data folder with real races> [next=<old recording.jsonl>]]");
    Console.WriteLine("wsr-lab icon <app.ico>");
    Console.WriteLine("wsr-lab gaps <old recording.jsonl>");
    Console.WriteLine("wsr-lab laps <old recording.jsonl> [its next part.jsonl]");
    Console.WriteLine("wsr-lab bill <recording.wsr, old recordings.jsonl or demo:busy|dry|drying|lmu> [me=<car number>] [other=<car number>|all] [picture=<output.png>]");
    Console.WriteLine("wsr-lab chat <output.png>");
    Console.WriteLine("wsr-lab track <output.png> [telemetry.ibt ... | old recording.jsonl | dry | busy | lmu]");
    Console.WriteLine("wsr-lab fuel <old recording.jsonl> [its next part.jsonl] [from=0]");
    Console.WriteLine("wsr-lab scout dry|busy|rain|<old recording.jsonl>[+<its next part>] [<another race> ...]");
    Console.WriteLine("wsr-lab timing <old recording.jsonl> [its next part.jsonl] [sectors=0,0.31,0.72] [live=yes]");
    Console.WriteLine("wsr-lab sectors <old recording.jsonl> [its next part.jsonl] [sectors=0,0.31,0.72] [every=60] [table=<laps.csv>]");
    Console.WriteLine("wsr-lab traffic <old recording.jsonl> [its next part.jsonl] [every=3 (every third car is the driver once)]");
    Console.WriteLine("wsr-lab incidents <old recording.jsonl[+its next part.jsonl]> [another race] [limit=25]");
    Console.WriteLine("wsr-lab strategy dry|two|together|long|day|busy|traffic|drying|rain|lmu|<recording.wsr or old recording.jsonl>[+<its next part>] [<another race> ...] [cars=4,7 (each once in the place of the player)] [obey=yes (he stops as he is told)] [show=yes (every plan)]");
    // Console.WriteLine("wsr-lab overlays <output.png> [scene=busy|dry|drying|lmu] [time=900] [scale=1] [size=100] [only=relative,fuel] [rows=1.4] [padding=0.5] [moving=yes]");  // 261226-160929 CLA
    Console.WriteLine("wsr-lab overlays <output.png> [scene=busy|dry|drying|lmu] [time=900] [scale=1] [size=100] [only=relative,fuel] [rows=1.4] [padding=0.5] [moving=yes] [with=weather:above;fuel:below] [clear=yes (see-through)] [wide=2.7] [high=1.8]");  // 261226-160929 CLA
    Console.WriteLine("wsr-lab sizes <folder> [scene=busy|dry|drying|lmu] [time=900] [scale=1] [only=relative,fuel] (each one from 50 to 300 percent, and pulled wider, narrower, higher and lower)");
    Console.WriteLine("wsr-lab tables <folder> [scale=1] [only=busy,lmu,garage,classes-3]");
    Console.WriteLine("wsr-lab tables <folder> <old recording.jsonl>[+<its next part>] [at=600,3000] [scale=1]");
    Console.WriteLine("wsr-lab remember <data folder> <old recording.jsonl> [another one ...]: past races for the app from recordings of Overlay Manager");
    Console.WriteLine("wsr-lab screen <output.png> [width=1920] [height=1080] [pixels=19] [from=1500]");
    Console.WriteLine("wsr-lab views <folder> [scale=1] [only=strategy,map,engineer] [colours=blind] [ground=bright|dark]");
    Console.WriteLine("wsr-lab cockpit <output.png> [only=now|small|wind|rpm|...] [scale=1] [ground=bright|dark] [colors=blind]");
    Console.WriteLine("wsr-lab now demo [scene=busy|dry|drying|rain|lmu] [time=3900] [player=45]");
    Console.WriteLine("wsr-lab now <old recording.jsonl> [its next part.jsonl]");
    Console.WriteLine("wsr-lab sound <folder> [voice=<speech.wav>]");
    Console.WriteLine("wsr-lab web [port=8765] [scene=busy|dry|drying|lmu] [start=drive|garage|stand|close]");
    Console.WriteLine("wsr-lab manuals <folder with PDFs> [texts=<folder for their text>]");
    Console.WriteLine("wsr-lab downloads <empty folder> (an invented Windows user with sixty new downloads, for wesimracers.exe --data <folder>; prints where they belong)");
    Console.WriteLine("wsr-lab replay <recording.wsr> [nameless=<copy without names.wsr>]");
    Console.WriteLine("wsr-lab replay demo [scene=iracing|lmu] [time=600]");
    Console.WriteLine("wsr-lab target <lap.blap> ... [telemetry.ibt ...], or target <output.png> [scale=1] [ground=bright|dark] [colours=blind] [ahead=3]");
    Console.WriteLine("wsr-lab inputs <output.png> <telemetry.ibt> [another.ibt (its best lap to compare with)] [at=80,95.5] [size=726x118] [with=compare:both;line:4] [clear=yes (see-through)] [ground=bright|dark]");
    Console.WriteLine("wsr-lab look <game-....look of a debug folder, or file of look-at-game.ps1> [every=10] [list=all|Replay,Flags]");
    Console.WriteLine("wsr-lab learn <folder with .ibt files, or LMU's UserData> [keep=<folder for what was learned>]");
    // Console.WriteLine("wsr-lab engineer [recording.wsr | old recording.jsonl [its next part.jsonl] | telemetry.ibt ...] [scene=iracing|lmu|busy|gt3|calm|alone|drying|rain|trouble|short|oval] [minutes=60] [level=quiet|normal|talkative] [lang=pt-BR]");  // 261226-201731 CLA
    Console.WriteLine("wsr-lab engineer [recording.wsr | old recording.jsonl [its next part.jsonl] | telemetry.ibt ...] [scene=iracing|lmu|busy|gt3|calm|alone|drying|rain|trouble|short|oval] [minutes=60] [sectors=0,0.31,0.72] [level=quiet|normal|talkative] [lang=pt-BR]");  // 261226-201731 CLA
    Console.WriteLine("                 [character=calmpro|motivator|toughcoach] [place=aftercorner|straights|anywhere] [delay=1] [held=no] [numbers=yes] [why=yes] [corners=yes (what every lap has lost where)] [cars=yes (telemetry with all cars in it)] [session=race|practice|qualifying (another sign on the door of the same drive)] [habit=BrakesEarly|SlowInside|Lifts,0.29,20,<from second>,<until second>] [coach=yes (against the best lap of such a car)]");
    Console.WriteLine("wsr-lab ask <question> [the next question ...] [scene=busy|dry|drying|rain|lmu|rf2, or one of the exam: G2] [recording=<file>] [time=900] [lang=en] [names=off] [character=calmpro|motivator|toughcoach]");
    Console.WriteLine("            [service=openai|anthropic|google|xai key=<key> [quick=<model>] [deep=<model>]] or [answers=<what a brain of ours says, one after the other: text with {paths} || tool:get_car {...} || ...>]");
    Console.WriteLine("wsr-lab exam [lang=en,pt-BR] [only=F,B1] [show=all] [service=openai|anthropic|google|xai key=<key> [model=<name>] [deep=yes|<name>] [times=3]]");
    Console.WriteLine("wsr-lab picture [scene=busy|dry|drying|rain|lmu|rf2, or one of the exam: G2] [recording=<file>] [time=900] [show=picture,calls,lookups] [lang=en] [names=on|off]");
    Console.WriteLine("wsr-lab garage [evening=lead|lead-buttons|lead-lmu|lead-loose|lead-ignored|quick|sure|trouble|lmu|bought|useless|prototype|own|fixed|race|keeps] [lang=pt-BR]");
    Console.WriteLine("wsr-lab garage <old recording.jsonl> [its next part.jsonl] [lang=pt-BR]   (what he would write about it without an AI)");
    Console.WriteLine("wsr-lab say [call=gap.] [lang=pt-BR] [set=1..6], or call=values");
    return 2;
}
