using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class ZPlanProbe
{
    [Fact]
    public void Every_option_changes_something()
    {
        if (Environment.GetEnvironmentVariable("PLAN_OUT") is not { } folder) return;
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var races = new List<(string Name, OverlayContext Context)>();
        foreach (var (name, script, at) in new (string, DemoScript, double)[]
        {
            ("ir900", DemoScript.Busy, 900), ("ir2157", DemoScript.Busy with { Player = 45 }, 2157), ("ir1500", DemoScript.Busy with { Player = 45 }, 1560), ("lmu", DemoScript.Busy with { Sim = Sim.LeMansUltimate }, 1622), ("rf2", DemoScript.Busy with { Sim = Sim.RFactor2 }, 1622),
            ("drying", DemoScript.Drying, 2250), ("rain", DemoScript.RainBegins, 2050), ("late", DemoScript.Busy, 3400),
        })
        {
            var context = SampleRace.Make(script, at);
            context.Example = false;
            races.Add((name, context));
        }
        var text = new StringBuilder();
        foreach (var overlay in AllOverlays.Create())
        {
            foreach (var option in overlay.Spec.Options)
            {
                IEnumerable<string> values = option switch
                {
                    SwitchOption s => [s.Default ? "off" : "on"],
                    NumberOption n => [n.Min.ToString(), n.Max.ToString()],
                    ChoiceOption c => c.Choices.Select(choice => choice.Value).Where(value => value != c.Default),
                    OrderOption o => o.Items.Select(item => "-" + item.Value),
                    _ => [],
                };
                foreach (var value in values)
                {
                    var where = new List<string>();
                    foreach (var (name, context) in races)
                        foreach (var garage in new[] { false, true })
                            foreach (var example in new[] { false, true })
                            {
                                (context.Garage, context.Example) = (garage, example);
                                if (Picture(overlay, context, new OverlaySettings(), fonts) != Picture(overlay, context, new OverlaySettings { Options = { [option.Id] = value } }, fonts)) where.Add(name + (garage ? "-garage" : "") + (example ? "-example" : ""));
                            }
                    text.AppendLine($"{overlay.Spec.Id}.{option.Id}={value}: {(where.Count == 0 ? "NOTHING CHANGES" : string.Join(' ', where.Take(6)))}");
                }
            }
            // Every column shows something somewhere.
            foreach (var column in overlay.Spec.Columns)
            {
                var seen = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var (name, context) in races)
                {
                    (context.Garage, context.Example) = (false, false);
                    var settings = new OverlaySettings { Columns = [.. overlay.Spec.Columns.Select(one => new ColumnSettings { Id = one.Id, On = one.Id == column.Id })] };
                    if (overlay.Spec.Options.Any(option => option.Id == "headers")) settings.Options["headers"] = "off";
                    if (overlay.Spec.Id == "fuel") settings.Options["outlook"] = "off";
                    var style = new OverlayStyle(overlay.Spec, settings, new LookSettings(), context.Race.Info, fonts, 19);
                    if (style.Columns.Length == 0) continue;
                    var (width, height) = overlay.Measure(context, style);
                    var list = new DisplayList();
                    list.Begin(width, height, style.Background);
                    overlay.Compose(context, style, list);
                    foreach (var command in list.Commands.ToArray())
                        if (command.Kind == DrawKind.Text && command.Box.X >= style.Columns[0].X - 1) seen.Add($"{list.TextOf(command)}");
                }
                text.AppendLine($"{overlay.Spec.Id} column {column.Id}: {string.Join(" | ", seen.Take(24))}");
            }
        }
        File.WriteAllText(Path.Combine(folder, "options.txt"), text.ToString());
    }

    private static string Picture(Overlay overlay, OverlayContext context, OverlaySettings settings, FontSet fonts)
    {
        var style = new OverlayStyle(overlay.Spec, settings, new LookSettings(), context.Race.Info, fonts, 19);
        var (width, height) = overlay.Measure(context, style);
        var list = new DisplayList();
        list.Begin(width, height, style.Background);
        overlay.Compose(context, style, list);
        var text = new StringBuilder($"{width}x{height}\n");
        foreach (var command in list.Commands.ToArray()) text.Append($"{command.Kind} {command.Box} {command.Hash} {command.X0} {command.Y0} {command.X1} {command.Y1} {command.Size} {command.Color}\n");
        return text.ToString();
    }
}
