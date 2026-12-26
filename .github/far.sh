set -o pipefail
mkdir -p out
new=$PWD
git fetch -q --depth 1 origin dacc5ed218ecc3fb6e2fdce8064cd4eeb6e039a7 && git worktree add -q --detach ../before FETCH_HEAD
mkdir -p ../cost ../cost-old ../his
cat > ../cost/Program.cs <<'CS'
using System.Diagnostics;
using Wsr.Core.Demo; using Wsr.Core.Drawing; using Wsr.Core.Knowledge; using Wsr.Core.Model; using Wsr.Core.Overlays; using Wsr.Core.Race; using Wsr.Core.Settings; using Wsr.Core.Util;
// cost <settings folder or "start"> <value pixels> [lmu]: what composing, comparing and painting costs in a second of the race, as the host does it
var isStart = args[0] == "start";
var settings = isStart ? new AppSettings() : new SettingsStore(args[0]).Current;
var pixels = float.Parse(args[1]);
var sim = args.Contains("lmu") ? Sim.LeMansUltimate : Sim.IRacing;
var (race, simulator, frame) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Busy with { Player = 45, Sim = sim }), new Frame());
simulator.RunUntil(1200, 0.25, frame, now => race.Update(now, simulator.Info));
var context = new OverlayContext(race) { Heart = new HeartRate(142, race.Now), Chat = SampleRace.Chat };
var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
var items = AllOverlays.Create().Select(overlay =>
{
    var one = settings.Overlay(overlay.Spec, null, sim);
    if (isStart) one = new OverlaySettings();
#if !OLD
    if (isStart) one = new OverlaySettings { TextSize = overlay.Spec.HundredPercent };
#endif
    var style = new OverlayStyle(overlay.Spec, one, settings.Look, race.Info, fonts, pixels);
    var (width, height) = overlay.Measure(context, style);
    return new Item(overlay, style, new Surface(width, height));
}).ToArray();
var dirty = new DirtyRegion();
const int seconds = 40;
for (var round = 0; round < 6; round++)
{
    foreach (var item in items) (item.Ticks, item.Paints, item.Area, item.Most) = (0, 0, 0, 0);
    for (var step = 0; step < seconds * 30; step++)
    {
        // iRacing speaks 60 times a second, here once for each step.
        simulator.Step(1 / 30.0, frame);
        // A driver who brakes hard and lets go slowly, and presses the throttle in a second.
        var t = simulator.Time % 7;
        float Ramp(double from, double to) => (float)Math.Clamp((t - from) / (to - from), 0, 1);
        frame.Player.Throttle = t < 3 ? 1 - Ramp(1.9, 2.05) : MathF.Pow(Ramp(4.3, 5.6), 1.6f);
        frame.Player.Brake = Ramp(2.0, 2.18) * (1 - (0.75f * MathF.Sqrt(Ramp(2.5, 4.1)))) * (1 - Ramp(4.1, 4.25));
        race.Update(frame, simulator.Info);
        foreach (var item in items)
        {
            if (step % (30 / item.Overlay.Spec.Rate) != 0) continue;
            var started = Stopwatch.GetTimestamp();
            (item.Now, item.Before) = (item.Before, item.Now);
            item.Now.Begin(item.Surface.Width, item.Surface.Height, item.Style.Background);
            item.Overlay.Compose(context, item.Style, item.Now);
            dirty.Clear();
            if (item.IsFresh) dirty.Add(item.Surface.Bounds);
            else dirty.Compare(item.Before, item.Now);
            if (!dirty.IsEmpty)
            {
#if OLD
                Painter.Paint(item.Surface, item.Now, fonts, dirty.Boxes);
#else
                if (!item.IsFresh && item.Now.StandsOnSame(item.Before)) Painter.PaintMoving(item.Surface, item.Before, item.Now, fonts, item.Backdrop);
                else Painter.Paint(item.Surface, item.Now, fonts, dirty.Boxes, item.Backdrop);
#endif
                item.Area += dirty.Area;
                item.Paints++;
            }
            item.IsFresh = false;
            var took = Stopwatch.GetTimestamp() - started;
            item.Ticks += took;
            item.Most = Math.Max(item.Most, took);
        }
    }
    foreach (var item in items) item.Best = Math.Min(item.Best, item.Ticks);
}
var sum = 0.0;
foreach (var item in items)
{
    var micros = item.Best * 1e6 / Stopwatch.Frequency / seconds;
    sum += micros;
    Console.WriteLine($"{item.Overlay.Spec.Id,-10} {item.Surface.Width,4} x {item.Surface.Height,-4} {item.Overlay.Spec.Rate,2} a second: {micros,7:F0} microseconds a second, {item.Best * 1e6 / Stopwatch.Frequency / seconds / item.Overlay.Spec.Rate,6:F1} for a picture, {item.Area / (double)seconds,9:F0} pixels a second");
}
Console.WriteLine($"all together {sum:F0} microseconds a second = {sum / 10000:F3} % of one core");

sealed class Item(Overlay overlay, OverlayStyle style, Surface surface)
{
    public Overlay Overlay => overlay; public OverlayStyle Style => style; public Surface Surface => surface;
    public DisplayList Now = new(), Before = new(); public bool IsFresh = true; public long Ticks, Best = long.MaxValue, Area, Most; public int Paints;
#if !OLD
    public Backdrop Backdrop { get; } = new();
#endif
}
CS
cat > ../cost/cost.csproj <<'XML'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><RunAnalyzers>false</RunAnalyzers><AssemblyName>Wsr.Lab</AssemblyName><InvariantGlobalization>true</InvariantGlobalization><AllowUnsafeBlocks>true</AllowUnsafeBlocks><DefineConstants>$(DefineConstants);$(Extra)</DefineConstants><TieredPGO>true</TieredPGO></PropertyGroup>
  <ItemGroup><ProjectReference Include="$(Work)/src/Wsr.Core/Wsr.Core.csproj" /></ItemGroup>
</Project>
XML
cp ../cost/* ../cost-old/
echo '{ "format": 1, "general": { "firstRunDone": true }, "look": { "textSize": 0.8 }, "overlays": {' > ../his/settings.json
for one in relative:1.36 standings:1.3 info:1 weather:1.1 tyres:1.5 map:2 heart:1.5 wind:1.2 chat:1 fuel:1 sectors:1 engineer:1 now:1 alerts:1 rpm:1 delta:1 inputs:1 radar:1 strategy:1; do echo "\"${one%%:*}\": { \"on\": true, \"placed\": true, \"textSize\": ${one##*:} },"; done >> ../his/settings.json
echo '"none": { } } }' >> ../his/settings.json
(cd ../cost && dotnet build cost.csproj -c Release -o app -v q -p:Work=$new -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u)
(cd ../cost-old && dotnet build cost.csproj -c Release -o app -v q -p:Work=$(cd ../before; pwd) -p:Extra=OLD -p:RunAnalyzers=false 2>&1 | grep -E "error|rror\(s\)" | sort -u)
for round in 1 2 3; do
  for who in cost-old cost; do cp -r ../his ../his-$who-$round; ../$who/app/Wsr.Lab ../his-$who-$round 14.11 > out/$who-$round.txt; echo "$who $round: $(tail -1 out/$who-$round.txt)"; done
done
for who in cost-old cost; do cp -r ../his ../his-$who-l; ../$who/app/Wsr.Lab ../his-$who-l 14.11 lmu > out/$who-lmu.txt; echo "$who LMU: $(tail -1 out/$who-lmu.txt)"; done
echo "start sizes of each version:"; ../cost-old/app/Wsr.Lab start 14.11 | tail -1; ../cost/app/Wsr.Lab start 14.11 | tee out/start.txt | tail -1
paste <(cut -c1-22,41- out/cost-old-2.txt) <(cut -c41- out/cost-2.txt)
