using System.Globalization;
using Wsr.Core.Model;
using Wsr.Core.Race;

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
        [Feeling.NoTraction] = [("traction-control", 1), ("traction-control-slip", 1), ("traction-control-gain", 1), ("rear-spring", -1), ("rear-bar", -1), ("rear-wing", 1)],
        [Feeling.Bottoms] = [("front-ride-height", 1), ("rear-ride-height", 1), ("front-heave-spring", 1), ("rear-heave-spring", 1), ("front-packer", 1), ("rear-packer", 1), ("front-bump-gap", -1), ("rear-bump-gap", -1)],
        [Feeling.Bouncy] = [("front-fast-bump", -1), ("rear-fast-bump", -1), ("front-heave-spring", -1), ("rear-heave-spring", -1)],
        [Feeling.SlowToReact] = [("front-bar", 1), ("front-slow-bump", 1), ("front-toe", -1)],
        // More load, and bars and springs that let the tyres follow the road. The rear first: that is the safe side.
        [Feeling.NoGrip] = [("rear-wing", 1), ("rear-bar", -1), ("front-bar", -1), ("rear-spring", -1), ("front-spring", -1)],
    };

    /// <summary>Bouncing on the straight comes from the air that sucks the car down and lets go of it again: there it needs height and stiffness. On bumps the same would make it worse.</summary>
    private static readonly (string Id, int More)[] AgainstTheAir = [("front-ride-height", 1), ("rear-ride-height", 1), ("front-heave-spring", 1), ("rear-heave-spring", 1)];

    /// <summary>With front-wheel drive the wheels that slip are the front ones, and a stiff rear keeps them on the ground.</summary>
    private static readonly (string Id, int More)[] TractionInFront = [("traction-control", 1), ("front-bar", -1), ("rear-bar", 1), ("front-spring", -1)];

    private static (string Id, int More)[]? CuresOf(Feeling complaint, FeelingPhase phase, CarFacts? car) => complaint switch
    {
        Feeling.Bouncy when phase == FeelingPhase.Straight => AgainstTheAir,
        Feeling.NoTraction when car?.Class == "TCR" => TractionInFront,
        _ => Cures.GetValueOrDefault(complaint),
    };

    /// <summary>What lets a wheel follow a kerb when there is less of it: the damping of quick moves, as iRacing's manuals say, then the bar that ties it to the other wheel, then the spring.</summary>
    private static readonly string[] OverKerbs = ["-fast-bump", "-bar", "-spring"];

    /// <summary>What carries the car at one end, the best for its height first: a pushrod does not touch the preload of a spring.</summary>
    private static readonly string[] Screws = ["-pushrod", "-perch", "-torsion-turns", "-heave-perch"], Ends = ["front", "rear"];

    /// <summary>Everything that can be turned, each thing once. Where the garage only shows the ride height, the height is offered and not the screws that carry it.</summary>
    public static IReadOnlyList<SetupLine> Offered(SetupSheet sheet)
    {
        List<SetupLine> shown = [.. Ends.Where(end => ScrewOf(sheet, end) is not null).Select(end => HeightOf(sheet, end)).OfType<SetupLine>()];
        return [.. SetupReader.Read(sheet).All.Where(line => line.Meaning is { Kind: LineKind.Setting, Area: not Area.Pressure, Wheel: null or Wheel.LeftFront or Wheel.LeftRear })
            .Where(line => !shown.Exists(height => IsScrew(line, EndOf(height.Meaning.Id)))).Concat(shown).DistinctBy(line => line.Meaning.Id)];
    }

    /// <summary>What is worth trying, the most promising first. Without a complaint: the car's settings in the recommended order.</summary>
    /// <param name="speed">How fast the corners are in which it bothers him, null when he has not said it.</param>
    public static IReadOnlyList<Contender> Propose(SetupSheet sheet, CarFacts? car, Feeling complaint, FeelingPhase phase, Func<string, float>? learned = null, CornerSpeed? speed = null)
    {
        var lines = Offered(sheet);
        IEnumerable<(SetupLine Line, int Up)> wanted;
        if (phase == FeelingPhase.Kerbs && complaint is Feeling.Understeer or Feeling.Oversteer or Feeling.Snappy && Softer(complaint == Feeling.Understeer ? "front" : "rear") is { Count: > 0 } softer)
            wanted = softer;
        else if (complaint is Feeling.Understeer or Feeling.Oversteer or Feeling.Snappy)
            // While he brakes nothing is as quick and as sure as the bias, and he can turn it back from the seat.
            wanted = ForSpeed(lines.Select(line => (line, Up: UpFor(line, SetupDifference.FactsOf(line, car), phase, complaint == Feeling.Understeer ? 1 : -1))).OrderBy(pair => OrderOf(pair.line, car)), speed)
                .OrderBy(pair => phase is not (FeelingPhase.Braking or FeelingPhase.Entry) || pair.Line.Meaning.Id != "brake-bias");
        else if (CuresOf(complaint, phase, car) is { } cures)
            wanted = ForSpeed(cures.SelectMany(cure => lines.Where(line => line.Meaning.Id == cure.Id).Select(line => (line, Up: UpForMore(line, SetupDifference.FactsOf(line, car)) * cure.More))), complaint == Feeling.NoGrip ? speed : null);
        else
            wanted = lines.Where(line => line.Meaning.Area <= Area.Alignment && (Balance.ContainsKey(line.Meaning.Id) || car?.TestOrder.Contains(line.Meaning.Id) == true)).OrderBy(line => OrderOf(line, car)).Select(line => (line, 1));
        return [.. wanted.Where(pair => pair.Up > 0 || (pair.Up < 0 && MayGo(sheet, pair.Line.Meaning.Id, -1, car))).Select(pair => Make(sheet, pair.Line.Meaning.Id, pair.Up, car, learned)).OfType<Contender>()];

        // The end that jumps on them. A lower car or another wing would only change how it drives everywhere else.
        List<(SetupLine Line, int Up)> Softer(string end) =>
            [.. OverKerbs.SelectMany(part => lines.Where(line => line.Meaning.Id == end + part)).Select(line => (line, Up: -UpForMore(line, SetupDifference.FactsOf(line, car)))).Where(pair => pair.Up != 0)];
    }

    /// <summary>In a slow corner there is hardly any downforce: whoever takes off wing against a push there has the push and less grip everywhere else. In fast ones wing and heights come first.</summary>
    private static IEnumerable<(SetupLine Line, int Up)> ForSpeed(IEnumerable<(SetupLine Line, int Up)> wanted, CornerSpeed? speed) => speed is not (CornerSpeed.Slow or CornerSpeed.Fast) ? wanted
        : wanted.OrderBy(pair => pair.Line.Meaning.Area is Area.Wing or Area.RideHeight == (speed == CornerSpeed.Slow));

    /// <summary>Which way a setting helps: 1 = more of it, -1 = less, 0 = it does not belong to that, or it differs from car to car.</summary>
    internal static int Helps(string id, Feeling complaint, FeelingPhase phase, CarFacts? car = null)
    {
        if (phase == FeelingPhase.Kerbs) return OverKerbs.Any(part => id.EndsWith(part, StringComparison.Ordinal)) ? -1 : 0;
        if (complaint is Feeling.Understeer or Feeling.Oversteer or Feeling.Snappy) return Balance.TryGetValue(id, out var balance) ? InPhase(phase, balance.Entry, balance.Middle, balance.Exit) * (complaint == Feeling.Understeer ? 1 : -1) : 0;
        return CuresOf(complaint, phase, car) is { } cures && Array.Find(cures, cure => cure.Id == id) is { Id: not null } known ? known.More : 0;
    }

    /// <summary>The setup with one thing turned up or down by a step that can be felt, and with what must go with it. Null when the car has no such setting or it is at its end.</summary>
    public static Contender? Make(SetupSheet sheet, string id, int up, CarFacts? car, Func<string, float>? learned = null)
    {
        if (Turn(sheet, id, line => up * SizeOf(line, car, learned), car, learned) is not var (changed, main, line)) return Aim(sheet, id, up);
        var changes = new List<SettingChange> { main };
        if (id == SetupDifference.RearWing && car?.Wing is { } rule)
        {
            var (from, to) = (SetupReader.Number(main.From), SetupReader.Number(main.To));
            // Beyond this one more wing only slows the car down.
            if (from.Unit == to.Unit && to.Number > from.Number && to.Number > rule.MostDownforceWing) return null;
            if (from.Unit == to.Unit && float.IsFinite(to.Number - from.Number)) AddHeight(rule, to.Number - from.Number);
        }
        // Another spring carries the car at another height. GT3 cars in iRacing move the perch by themselves: there the height is a setting and stays.
        else if ((id.EndsWith("-spring", StringComparison.Ordinal) && !id.Contains("roll", StringComparison.Ordinal) && !id.Contains("tender", StringComparison.Ordinal)) || id.EndsWith("-torsion-bar", StringComparison.Ordinal))
        {
            if (HeightOf(sheet, EndOf(id)) is { } now && AimAt(sheet, now, now.Number) is { } back) changes.Add(back);
        }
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
            else if (HeightOf(sheet, end) is { } now && AimAt(sheet, now, now.Number + (height * SetupReader.PerMillimetre(now.Unit))) is { } aim) changes.Add(aim with { Words = "keeps the balance" });
        }
    }

    /// <summary>The same change on another setup. Null when it is at its end there, or would be too low.</summary>
    /// <param name="isFurther">Once more on top of itself.</param>
    public static Contender? OnTopOf(Contender change, SetupSheet sheet, CarFacts? car, Func<string, float>? learned = null, bool isFurther = false) =>
        MayGo(sheet, change.SettingId, change.Up, car, isFurther) ? Make(sheet, change.SettingId, change.Up, car, learned) : null;

    private static bool MayGo(SetupSheet sheet, string id, int up, CarFacts? car, bool isFurther = false) => up > 0 || !id.EndsWith("-ride-height", StringComparison.Ordinal) || MayGoDown(sheet, EndOf(id), car, isFurther);

    /// <summary>
    /// A car that is lower than the rules allow does not leave the garage, and most setups have the front as low as it may be. So nobody is told to lower it where the
    /// lowest height is not known, or where there is no room for a step that can be felt; at the rear there mostly is room for one, and nobody knows about two. LMU says by itself how far it goes.
    /// </summary>
    private static bool MayGoDown(SetupSheet sheet, string end, CarFacts? car, bool isFurther)
    {
        var lines = SetupReader.Read(sheet).All;
        if (lines.FirstOrDefault(line => line.Meaning.Id == end + "-ride-height") is not { Position: < 0 } height) return true;
        if (SetupDifference.FactsOf(height, car) is not { Min: var least } || float.IsNaN(least)) return end == "rear" && !isFurther;
        // The splitter hangs lower than the car.
        var lowest = end == "rear" ? height.Number : lines.Where(line => line.Path.EndsWith("FrontSplitterHeight", StringComparison.Ordinal) && line.Number > 0).Select(line => line.Number).Append(height.Number).Min();
        return lowest - least >= DropOf(end) * SetupReader.PerMillimetre(height.Unit);
    }

    /// <summary>Millimetres that can be felt.</summary>
    private static int DropOf(string end) => end == "front" ? 2 : 3;

    // ---- ride heights that the garage only shows ----

    /// <summary>Another ride height: two millimetres in front, three at the rear.</summary>
    private static Contender? Aim(SetupSheet sheet, string id, int up)
    {
        if (!id.EndsWith("-ride-height", StringComparison.Ordinal) || HeightOf(sheet, EndOf(id)) is not { } now) return null;
        var millimetres = DropOf(EndOf(id));
        var way = up > 0 ? now.Meaning.Up : now.Meaning.Down;
        return AimAt(sheet, now, now.Number + (up * millimetres * SetupReader.PerMillimetre(now.Unit))) is not { } change ? null
            : new Contender($"{SettingNames.NameOf(id)}: {millimetres} mm {way}", sheet, [change with { Words = way }], FeelFor(Area.RideHeight), id, up);
    }

    /// <summary>A screw that is turned until this end of the car stands so high. Null when there is none.</summary>
    private static SettingChange? AimAt(SetupSheet sheet, SetupLine height, float number) => ScrewOf(sheet, EndOf(height.Meaning.Id)) is not { } screw ? null
        : new SettingChange(screw.Path, SettingNames.NameOf(screw.Meaning.Id), screw.Meaning.Id, screw.Text, $"until the {EndOf(height.Meaning.Id)} ride height shows {number.ToString("F" + height.Decimals, CultureInfo.InvariantCulture)} {height.Unit}", float.NaN, IsReading: false) { Area = Area.RideHeight, Until = (height.Meaning.Id, number) };

    private static string EndOf(string id) => id.StartsWith("front", StringComparison.Ordinal) ? "front" : "rear";

    private static bool IsScrew(SetupLine line, string end) => line.Meaning.Kind == LineKind.Setting && Screws.Any(screw => line.Meaning.Id == end + screw);

    private static SetupLine? ScrewOf(SetupSheet sheet, string end) => SetupReader.Read(sheet).All.Where(line => IsScrew(line, end)).MinBy(line => Array.IndexOf(Screws, line.Meaning.Id[end.Length..]));

    /// <summary>The ride height where the car only shows it, null where it can be set directly or is not shown.</summary>
    private static SetupLine? HeightOf(SetupSheet sheet, string end) => SetupReader.Read(sheet).All.FirstOrDefault(line => line.Meaning.Kind == LineKind.Reading && line.Meaning.Id == end + "-ride-height");

    /// <summary>A height that is only shown stands where its screws stand in the order of the car.</summary>
    public static int OrderOf(SetupLine line, CarFacts? car)
    {
        var own = SetupDifference.OrderOf(line.Meaning, car);
        return line.Meaning.Kind == LineKind.Reading ? Screws.Min(screw => Math.Min(own, SetupDifference.OrderOf(line.Meaning with { Id = EndOf(line.Meaning.Id) + screw }, car))) : own;
    }

    // ---- one setting ----

    /// <param name="by">How far its number shall move.</param>
    private static (SetupSheet Sheet, SettingChange Change, SetupLine Line)? Turn(SetupSheet sheet, string id, Func<SetupLine, float> by, CarFacts? car, Func<string, float>? learned)
    {
        var lines = SetupReader.Read(sheet).All.Where(line => line.Meaning.Kind == LineKind.Setting && line.Meaning.Id == id).ToList();
        if (lines.Count == 0) return null;
        var (values, positions) = (new Dictionary<string, string>(sheet.Values), new Dictionary<string, SettingPosition>(sheet.Positions));
        foreach (var line in lines)
        {
            var facts = SetupDifference.FactsOf(line, car);
            var step = SetupDifference.StepOf(line, facts, learned);
            if (line.Position >= 0)
            {
                // LMU: one click is one position. The number goes up with it, but the bias is counted from the front, and on some cars the dampers run backwards.
                var way = id == "brake-bias" ? -1 : 1;
                var clicks = Math.Max(1, (int)MathF.Round(float.IsNaN(step) || step == 0 ? 1 : MathF.Abs(by(line)) / step)) * Math.Sign(by(line)) * way;
                var position = Math.Clamp(line.Position + clicks, Math.Max(0, line.Lowest), line.Highest < 0 ? int.MaxValue : line.Highest);
                // Below the first step the driving aids are off, and that is not what is tested here.
                if (position == line.Position || (position == 0 && line.Meaning.Area == Area.Cockpit)) return null;
                positions[line.Path] = new SettingPosition(position, line.Lowest, line.Highest);
                // Steps are counted from one. What comes before is called otherwise, "Detached" for a bar.
                var (next, apart) = (line.Number + (step * (position - line.Position) * way), Math.Abs(position - line.Position));
                if (IsBeyondZero(line, next)) return null;
                var isKnown = (line.Unit.Length > 0 ? !float.IsNaN(next) : next >= 1) && (line.Meaning.Area != Area.Dampers || facts is { Amount: not Direction.Unknown });
                values[line.Path] = isKnown ? Written(line, next).Split(" (")[0] : $"{apart} {(apart == 1 ? "click" : "clicks")} {(position > line.Position ? "up" : "down")}";
                continue;
            }
            if (facts is not null && SetupDifference.PlaceIn(facts.Choices, line.Text) is >= 0 and var at)
            {
                // The garage offers a list, and the next one in it is a step.
                var beside = at + Math.Sign(by(line));
                if (beside < 0 || beside == facts.Choices.Count || (line.Meaning.Area == Area.Cockpit && facts.Choices[beside] is "Off" or "0")) return null;
                values[line.Path] = facts.Choices[beside] + line.Text[facts.Choices[at].Length..];
                continue;
            }
            if (float.IsNaN(line.Number)) return null;
            var number = line.Number + by(line);
            if (!float.IsNaN(step) && step > 0) number = line.Number + (MathF.Round(by(line) / step) * step);
            // Limits that the car does not keep to now are from another version of the game.
            if (facts is not null && !(line.Number < facts.Min || line.Number > facts.Max)) number = Math.Clamp(number, float.IsNaN(facts.Min) ? float.MinValue : facts.Min, float.IsNaN(facts.Max) ? float.MaxValue : facts.Max);
            // Only lengths and angles have another side of zero. Most dials begin at one, so for them it is no end that can be reached.
            if (number < 0 && line.Number >= 0 && line.Unit is not ("mm" or "cm" or "in" or "deg")) number = line.Unit.Length == 0 ? line.Number : 0;
            if (IsBeyondZero(line, number)) number = 0;
            // Without its driving aids it is another car, and that is not what is tested here.
            if (MathF.Abs(number - line.Number) < 0.0001f || number == facts?.Off) return null;
            // The garage shows the wing on two pages.
            foreach (var (path, text) in sheet.Values)
                if (text == line.Text && SettingNames.Of(path, sheet.Values.ContainsKey) is var meaning && meaning.Id == id && meaning.Wheel == line.Meaning.Wheel) values[path] = Written(line, number);
        }
        var changed = sheet with { Values = values, Positions = positions, Origin = SetupOrigin.Unknown };
        var change = SetupDifference.Between(sheet, changed, car, learned).FirstOrDefault(change => change.SettingId == id);
        if (change is null) return null;
        // Without a known step the garage may not offer exactly this number.
        var known = SetupDifference.FactsOf(lines[0], car);
        var isExact = lines[0].Position >= 0 || !float.IsNaN(SetupDifference.StepOf(lines[0], known, learned)) || SetupDifference.PlaceIn(known?.Choices ?? [], lines[0].Text) >= 0;
        return (changed, isExact ? change : change with { To = "about " + change.To }, lines[0]);
    }

    /// <summary>No wheel shall lean outwards, and a rear axle that toes out steps out without a warning. Whoever drives like that already may go on.</summary>
    private static bool IsBeyondZero(SetupLine line, float number) =>
        line.Meaning.Id.EndsWith("-camber", StringComparison.Ordinal) ? line.Number <= 0 && number > 0 : line.Meaning.Id == "rear-toe" && line.Number >= 0 && number < 0;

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

    /// <summary>Large enough to be felt: twice the effect needs a quarter of the laps. In the unit of the setting.</summary>
    private static float SizeOf(SetupLine line, CarFacts? car, Func<string, float>? learned)
    {
        var facts = SetupDifference.FactsOf(line, car);
        var (step, millimetre) = (SetupDifference.StepOf(line, facts, learned), SetupReader.PerMillimetre(line.Unit));
        var size = line.Meaning.Area switch
        {
            Area.Wing => 1,
            Area.RideHeight when line.Meaning.Id.EndsWith("ride-height", StringComparison.Ordinal) => DropOf(EndOf(line.Meaning.Id)) * millimetre,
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

    /// <summary>1 when more of this setting is a higher number on this car, -1 when it is a lower one, 0 when nobody knows, or when the car has no such thing.</summary>
    public static int WayOf(SetupSheet sheet, string id, CarFacts? car) =>
        Offered(sheet).FirstOrDefault(line => line.Meaning.Id == id) is not { } line ? 0 : id.EndsWith("-camber", StringComparison.Ordinal) ? -1 : UpForMore(line, SetupDifference.FactsOf(line, car));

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
