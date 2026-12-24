using System.Globalization;
using Wsr.Core.Model;

namespace Wsr.Core.Setup;

/// <summary>One of the setups in a test: a complete one that is loaded, or the first one with a change.</summary>
/// <param name="Sheet">How the garage will look. What the game works out itself is still the old number.</param>
/// <param name="Changes">What to do in the garage, corrections included. Empty for a complete setup.</param>
/// <param name="Feel">What to pay attention to.</param>
/// <param name="SettingId">The setting that is changed, empty for a complete setup.</param>
/// <param name="Up">Which way: above zero = its number goes up.</param>
internal sealed record Contender(string Name, SetupSheet Sheet, IReadOnlyList<SettingChange> Changes, string Feel, string SettingId = "", int Up = 0);

/// <summary>
/// Turns "the front pushes in the middle" into changes for this car, each with the corrections that belong to it, old and new
/// values. What the car library knows comes first; where it knows nothing, only settings with a real unit are touched, whose
/// effect is the same on every car. A direction nobody knows is never claimed.
/// </summary>
internal static class Recipes
{
    /// <summary>
    /// What happens to the balance when the number goes up, or for clicks when there is more of it: 1 = more oversteer,
    /// -1 = more understeer, 0 = different from car to car. In braking and entry, middle, exit.
    /// </summary>
    private static readonly Dictionary<string, (int Entry, int Middle, int Exit)> Balance = new()
    {
        ["rear-wing"] = (-1, -1, -1), ["front-wing"] = (1, 1, 1), ["front-ride-height"] = (-1, -1, -1), ["rear-ride-height"] = (1, 1, 1),
        ["front-bar"] = (-1, -1, -1), ["rear-bar"] = (1, 1, 1), ["front-roll-spring"] = (-1, -1, -1), ["front-spring"] = (-1, -1, -1), ["rear-spring"] = (1, 1, 1), ["front-torsion-bar"] = (-1, -1, -1), ["rear-torsion-bar"] = (1, 1, 1),
        ["diff-preload"] = (-1, 0, 0), ["front-slow-bump"] = (-1, 0, 0), ["front-slow-rebound"] = (0, 0, -1), ["rear-slow-rebound"] = (-1, 0, 0),
        ["brake-bias"] = (-1, 0, 0), ["front-camber"] = (0, -1, 0), ["rear-camber"] = (0, 1, 0), ["front-toe"] = (-1, 0, 0), ["rear-toe"] = (-1, 0, -1),
    };

    /// <summary>Complaints that are not about balance alone: what helps, the most likely first. 1 = more of it.</summary>
    private static readonly Dictionary<Feeling, (string Id, int More)[]> Cures = new()
    {
        [Feeling.UnstableBraking] = [("brake-bias", 1), ("rear-ride-height", -1), ("diff-preload", 1), ("rear-wing", 1)],
        [Feeling.LocksFront] = [("brake-bias", -1), ("brake-pressure", -1)],
        [Feeling.LocksRear] = [("brake-bias", 1), ("brake-pressure", -1)],
        [Feeling.NoTraction] = [("traction-control", 1), ("rear-spring", -1), ("rear-bar", -1), ("rear-wing", 1)],
        [Feeling.Bottoms] = [("front-ride-height", 1), ("rear-ride-height", 1), ("front-heave-spring", 1), ("rear-heave-spring", 1), ("front-packer", 1)],
        [Feeling.Bouncy] = [("front-fast-bump", -1), ("rear-fast-bump", -1), ("front-heave-spring", 1), ("rear-heave-spring", 1)],
        [Feeling.SlowToReact] = [("front-bar", 1), ("front-slow-bump", 1), ("front-toe", -1)],
    };

    /// <summary>What is worth trying, the most promising first. Without a complaint: the car's settings in the recommended order.</summary>
    public static IReadOnlyList<Contender> Propose(SetupSheet sheet, CarFacts? car, Feeling complaint, FeelingPhase phase, Func<string, float>? learned = null)
    {
        var lines = SetupReader.Read(sheet).Where(line => line.Meaning is { Kind: LineKind.Setting, Area: not Area.Pressure } && line.Meaning.Place is Corner4.Whole or Corner4.LeftFront or Corner4.LeftRear).DistinctBy(line => line.Meaning.Id).ToList();
        IEnumerable<(SetupLine Line, int Up)> wanted;
        if (complaint is Feeling.Understeer or Feeling.Oversteer or Feeling.Snappy)
            wanted = lines.Select(line => (line, Up: UpFor(line, SetupDifference.FactsOf(line, car), phase, complaint == Feeling.Understeer ? 1 : -1))).OrderBy(pair => SetupDifference.OrderOf(pair.line.Meaning, car));
        else if (Cures.TryGetValue(complaint, out var cures))
            wanted = cures.SelectMany(cure => lines.Where(line => line.Meaning.Id == cure.Id).Select(line => (line, Up: UpForMore(line, SetupDifference.FactsOf(line, car)) * cure.More)));
        else
            wanted = lines.Where(line => line.Meaning.Area <= Area.Alignment && (Balance.ContainsKey(line.Meaning.Id) || car?.TestOrder.Contains(line.Meaning.Id) == true)).OrderBy(line => SetupDifference.OrderOf(line.Meaning, car)).Select(line => (line, 1));
        return [.. wanted.Where(pair => pair.Up != 0).Select(pair => Make(sheet, pair.Line.Meaning.Id, pair.Up, car, learned)).OfType<Contender>()];
    }

    /// <summary>The setup with one thing turned up or down by a step that can be felt, and with what must go with it. Null when the car has no such setting or it is at its end.</summary>
    public static Contender? Make(SetupSheet sheet, string id, int up, CarFacts? car, Func<string, float>? learned = null)
    {
        if (Turn(sheet, id, line => up * SizeOf(line, SetupDifference.FactsOf(line, car), StepOf(line, car, learned)), car, learned) is not var (changed, main, line)) return null;
        var changes = new List<SettingChange> { main };
        if (id == SetupDifference.RearWing && car?.Wing is { } rule)
        {
            var (from, to) = (SetupReader.Number(main.From).Number, SetupReader.Number(main.To).Number);
            // Beyond this one more wing only slows the car down.
            if (to > from && to > rule.MostDownforceWing) return null;
            if (float.IsFinite(to - from)) AddHeight(rule, to - from);
        }
        else if (line.Meaning.Area == Area.Springs || id.EndsWith("heave-spring", StringComparison.Ordinal)) KeepHeight();
        var way = main.Words.Length > 0 ? main.Words : up > 0 ? "up" : "down";
        return new Contender($"{main.Name}: {way}", changed, changes, FeelFor(line.Meaning.Area), id, up);

        // Always the end that goes up: lowering a car can put it below the height that the rules allow.
        void AddHeight(WingRule wing, float by)
        {
            var (end, height) = by > 0 ? ("rear", wing.RearPerStepUp * by) : ("front", wing.FrontPerStepDown * -by);
            if (!(height > 0)) return;
            if (Turn(changed, end + "-ride-height", line => height * SetupReader.PerMillimetre(line.Unit), car, learned) is var (raised, correction, _))
            {
                changed = raised;
                changes.Add(correction with { Words = "keeps the balance" });
            }
            else if (HeightOf(sheet, end) is { } now) AddTarget(end, $"{(now.Number + (height * SetupReader.PerMillimetre(now.Unit))).ToString("F" + now.Decimals, CultureInfo.InvariantCulture)} {now.Unit}");
        }

        // GT3 cars in iRacing move the perch with the spring by themselves: there the height is a setting and stays.
        void KeepHeight()
        {
            var end = id.StartsWith("front", StringComparison.Ordinal) ? "front" : "rear";
            if (HeightOf(sheet, end) is { } now) AddTarget(end, now.Text);
        }

        void AddTarget(string end, string height)
        {
            var screw = SetupReader.Read(sheet).FirstOrDefault(other => other.Meaning.Kind == LineKind.Setting && (other.Meaning.Id == end + "-perch" || other.Meaning.Id == end + "-pushrod" || other.Meaning.Id == end + "-torsion-turns"));
            if (screw is null) return;
            changes.Add(new SettingChange(screw.Path, SettingNames.NameOf(screw.Meaning.Id), screw.Meaning.Id, screw.Text, $"until the {end} ride height shows {height}", float.NaN, IsReading: false));
        }
    }

    /// <summary>The ride height where the car only shows it, null where it can be set directly or is not shown.</summary>
    private static SetupLine? HeightOf(SetupSheet sheet, string end) => SetupReader.Read(sheet).FirstOrDefault(line => line.Meaning.Kind == LineKind.Reading && line.Meaning.Id == end + "-ride-height");

    // ---- one setting ----

    /// <param name="by">How far its number shall move.</param>
    private static (SetupSheet Sheet, SettingChange Change, SetupLine Line)? Turn(SetupSheet sheet, string id, Func<SetupLine, float> by, CarFacts? car, Func<string, float>? learned)
    {
        var lines = SetupReader.Read(sheet).Where(line => line.Meaning.Kind == LineKind.Setting && line.Meaning.Id == id).ToList();
        if (lines.Count == 0) return null;
        var (values, positions) = (new Dictionary<string, string>(sheet.Values), new Dictionary<string, SettingPosition>(sheet.Positions));
        foreach (var line in lines)
        {
            var step = StepOf(line, car, learned);
            if (line.Position >= 0)
            {
                // LMU: one click is one position, and nearly everywhere the number goes up with it.
                var clicks = Math.Max(1, (int)MathF.Round(float.IsNaN(step) || step == 0 ? 1 : MathF.Abs(by(line)) / step)) * Math.Sign(by(line)) * (id == "brake-bias" ? -1 : 1);
                var position = Math.Clamp(line.Position + clicks, Math.Max(0, line.Lowest), line.Highest < 0 ? int.MaxValue : line.Highest);
                if (position == line.Position) return null;
                positions[line.Path] = new SettingPosition(position, line.Lowest, line.Highest);
                values[line.Path] = float.IsNaN(step) ? $"{Math.Abs(position - line.Position)} {(Math.Abs(position - line.Position) == 1 ? "click" : "clicks")} {(position > line.Position ? "up" : "down")}" : Written(line, line.Number + (step * (position - line.Position) * (id == "brake-bias" ? -1 : 1)));
                continue;
            }
            var facts = SetupDifference.FactsOf(line, car);
            if (facts is not null && SetupDifference.PlaceIn(facts.Choices, line.Text) is >= 0 and var at)
            {
                // The garage offers a list, and the next one in it is a step.
                var next = at + Math.Sign(by(line));
                if (next < 0 || next == facts.Choices.Count || (line.Meaning.Area == Area.Cockpit && facts.Choices[next] is "Off" or "0")) return null;
                values[line.Path] = facts.Choices[next] + line.Text[facts.Choices[at].Length..];
                continue;
            }
            if (float.IsNaN(line.Number)) return null;
            var number = line.Number + by(line);
            if (!float.IsNaN(step) && step > 0) number = line.Number + (MathF.Round(by(line) / step) * step);
            if (facts is not null) number = Math.Clamp(number, float.IsNaN(facts.Min) ? float.MinValue : facts.Min, float.IsNaN(facts.Max) ? float.MaxValue : facts.Max);
            // Without its driving aids it is another car, and that is not what is tested here.
            if (MathF.Abs(number - line.Number) < 0.0001f || number == facts?.Off || (number < 0 && line.Number >= 0 && line.Unit.Length == 0)) return null;
            // The garage shows the wing on two pages.
            foreach (var (path, text) in sheet.Values)
                if (text == line.Text && SettingNames.Of(path, sheet.Values.ContainsKey) is var meaning && meaning.Id == id && meaning.Place == line.Meaning.Place) values[path] = Written(line, number);
        }
        var changed = sheet with { Name = sheet.Name, Values = values, Positions = positions };
        var change = SetupDifference.Between(sheet, changed, car, learned).FirstOrDefault(change => change.SettingId == id);
        if (change is null) return null;
        // Without a known step the garage may not offer exactly this number.
        var isExact = lines[0].Position >= 0 || !float.IsNaN(StepOf(lines[0], car, learned)) || SetupDifference.PlaceIn(SetupDifference.FactsOf(lines[0], car)?.Choices ?? [], lines[0].Text) >= 0;
        return (changed, isExact ? change : change with { To = "about " + change.To }, lines[0]);
    }

    /// <summary>The text of the garage with another number in it: "+0.5 mm" becomes "+0.7 mm", "4 (TC B)" becomes "3 (TC B)".</summary>
    private static string Written(SetupLine line, float number)
    {
        var text = line.Text;
        var from = text.AsSpan().IndexOfAnyInRange('0', '9');
        if (from < 0) return text;
        var to = from;
        while (to < text.Length && (char.IsAsciiDigit(text[to]) || (text[to] == '.' && to + 1 < text.Length && char.IsAsciiDigit(text[to + 1])))) to++;
        var hasSign = from > 0 && text[from - 1] is '-' or '\u2212' or '+';
        var plus = number > 0 && (text[..from].Contains('+') || (hasSign && line.Meaning.Id.EndsWith("toe", StringComparison.Ordinal))) ? "+" : "";
        return string.Concat(text.AsSpan(0, hasSign ? from - 1 : from), plus, number.ToString("F" + line.Decimals, CultureInfo.InvariantCulture), text.AsSpan(to));
    }

    /// <summary>What the library says, else what was learned from the setups of this car. Dials and clicks go one by one.</summary>
    private static float StepOf(SetupLine line, CarFacts? car, Func<string, float>? learned)
    {
        if (SetupDifference.FactsOf(line, car) is { Step: > 0 } facts) return facts.Step;
        var seen = learned?.Invoke(line.Meaning.Id) ?? float.NaN;
        return !float.IsNaN(seen) ? seen : line.Unit.Length == 0 && line.Decimals == 0 ? 1 : float.NaN;
    }

    /// <summary>Large enough to be felt: twice the effect needs a quarter of the laps. In the unit of the setting.</summary>
    private static float SizeOf(SetupLine line, SettingFacts? facts, float step)
    {
        var millimetre = SetupReader.PerMillimetre(line.Unit);
        var size = line.Meaning.Area switch
        {
            Area.Wing => 1,
            Area.RideHeight when line.Meaning.Id.EndsWith("ride-height", StringComparison.Ordinal) => (line.Meaning.Id[0] == 'f' ? 2 : 3) * millimetre,
            Area.RideHeight or Area.Springs or Area.Bars when line.Unit is "N/mm" or "lbf/in" => MathF.Abs(line.Number) * 0.1f,
            Area.Bars or Area.Springs or Area.RideHeight => (facts is { Min: var least, Max: var most } && most - least >= 6 ? 2 : 1) * millimetre,
            Area.Differential => line.Unit switch { "Nm" => 20, "ft" => 15, "%" => 10, _ => 2 },
            Area.Dampers => 3,
            Area.Alignment => line.Meaning.Id.EndsWith("camber", StringComparison.Ordinal) ? 0.3f : line.Unit == "deg" ? 0.1f : 0.4f * millimetre,
            _ => 1,
        };
        return float.IsNaN(step) ? size : Math.Max(step, size);
    }

    // ---- which way ----

    /// <summary>1 when the number must go up for this change of balance, -1 when down, 0 when nobody knows.</summary>
    /// <param name="oversteer">1 = more of it is wanted, -1 = less.</param>
    private static int UpFor(SetupLine line, SettingFacts? facts, FeelingPhase phase, int oversteer)
    {
        if (facts is not null)
        {
            var effect = facts.MoreOversteer;
            var known = InPhase(phase, (int)effect.Entry, (int)effect.Middle, (int)effect.Exit);
            if (known != 0) return known * oversteer;
        }
        return Balance.TryGetValue(line.Meaning.Id, out var balance) ? InPhase(phase, balance.Entry, balance.Middle, balance.Exit) * oversteer * (line.HasRealUnit ? 1 : (int)(facts?.Amount ?? Direction.Unknown)) : 0;
    }

    /// <summary>For the whole corner a setting counts only when it does the same in all phases where it does anything.</summary>
    private static int InPhase(FeelingPhase phase, int entry, int middle, int exit) => phase switch
    {
        FeelingPhase.Braking or FeelingPhase.Entry => entry,
        FeelingPhase.Middle => middle,
        FeelingPhase.Exit => exit,
        _ => Math.Min(entry, Math.Min(middle, exit)) < 0 && Math.Max(entry, Math.Max(middle, exit)) > 0 ? 0 : Math.Sign(entry + middle + exit),
    };

    private static int UpForMore(SetupLine line, SettingFacts? facts) => line.HasRealUnit ? 1 : (int)(facts?.Amount ?? Direction.Unknown);

    private static string FeelFor(Area area) => area switch
    {
        Area.Wing => "Fast corners and braking: does the rear stay where it is?",
        Area.RideHeight => "Fast corners: does it turn in better, and does the floor touch the ground?",
        Area.Bars => "The middle of the corner: does the front hold the line?",
        Area.Differential => "Letting go of the throttle, and going back on it.",
        Area.Springs => "Slow corners: grip in the middle, traction on the way out.",
        Area.Dampers => "Turning in, and the kerbs.",
        Area.Alignment => "Turning in, and the middle of long corners.",
        Area.Brakes => "Braking: which end gives up first?",
        _ => "The way out of slow corners.",
    };
}
