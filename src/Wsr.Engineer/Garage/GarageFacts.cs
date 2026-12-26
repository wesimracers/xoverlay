using System.Globalization;
using Wsr.Core.Setup;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Garage;

/// <summary>Puts what the setup lab knows into facts, for the fixed sentences and for the brains. It only ever sees what the lab gives out for an AI, so no value of a restricted setup can get here.</summary>
internal static class GarageFacts
{
    /// <summary>What the last words about a change say, and how that is called in the list "way" of Words/Data.</summary>
    private static readonly (string Words, string Way)[] Ways =
    [
        ("more wing", "raise"), ("less wing", "lower"), ("higher", "raise"), ("lower", "lower"), ("stiffer", "stiffen"), ("softer", "soften"), ("to the front", "forward"), ("to the rear", "rearward"), ("toe-in", "toe-in"), ("toe-out", "toe-out"),
        ("more camber", "increase"), ("less camber", "reduce"), ("more help", "increase"), ("less help", "reduce"), ("larger", "increase"), ("smaller", "reduce"), ("more", "increase"), ("less", "reduce"), ("fewer", "reduce"), ("up", "up"), ("down", "down"),
    ];

    /// <summary>"soften the front bar". Without a direction that is known for sure: only the setting.</summary>
    public static FactSheet Change(this FactSheet sheet, string key, SettingChange change) => sheet.Change(key, IdOf(change), WayOf(change));

    /// <summary>A screw is turned for the ride height it carries: that is what the driver wants to know. And what the garage of his car calls a third spring he does not find as a heave spring.</summary>
    private static string IdOf(SettingChange change) => change.Until.Height.Length > 0 ? change.Until.Height
        : change.Name.Contains(" third ", StringComparison.Ordinal) ? change.SettingId.Replace("-heave-", "-third-", StringComparison.Ordinal) : change.SettingId;

    private static string WayOf(SettingChange change)
    {
        var way = Array.Find(Ways, way => change.Words.EndsWith(way.Words, StringComparison.Ordinal)).Way ?? "";
        // Without a word of its own a toe or a wedge that goes "up" says nothing.
        return way is "toe-in" or "toe-out" && !change.SettingId.EndsWith("toe", StringComparison.Ordinal) ? "" : way;
    }

    /// <summary>What to do now: the change itself with its numbers, and that there is more on the screen.</summary>
    public static FactSheet ToDo(this FactSheet sheet, IReadOnlyList<SettingChange>? toDo)
    {
        if (toDo is not [var main, ..]) return sheet;
        sheet.Change("change", main);
        if (toDo.Count > 1) sheet.Word("rest", "yes");
        if (main.Until is { Height.Length: > 0, Number: var number })
        {
            // The garage only shows the height. What can be turned there is the screw.
            sheet.Change("with", main.SettingId, "");
            return float.IsNaN(number) ? sheet : sheet.Setting("shows", Plain(number.ToString("0.##", CultureInfo.InvariantCulture)));
        }
        if (NumberIn(main.From) is { } from && NumberIn(main.To) is { } to && from != to) sheet.Setting("from", from).Setting("to", to);
        return sheet;
    }

    /// <summary>One change and how far: in clicks, up to a ride height, or from one number to another. Without any of them only the way, and the value is on the screen.</summary>
    public static FactSheet HowFar(this FactSheet sheet, SettingChange change)
    {
        // What takes more clicks is read off the screen.
        const float most = 9;
        const string about = "about ";
        if (change.Until.Height.Length > 0) return sheet.ToDo([change]);
        sheet.Change("change", change);
        if (MathF.Abs(change.Steps) is >= 1 and <= most and var clicks) return sheet.Add("clicks", clicks, FactKind.Count);
        var isAbout = change.To.StartsWith(about, StringComparison.Ordinal);
        return NumberIn(change.From) is { } from && NumberIn(isAbout ? change.To[about.Length..] : change.To) is { } to && from != to ? sheet.Setting("from", from).Setting(isAbout ? "about" : "to", to) : sheet;
    }

    /// <summary>A dial in the cockpit: from the number that he reads there to the one it should be. Without numbers one click.</summary>
    public static FactSheet Dial(this FactSheet sheet, DialTurn turn)
    {
        sheet.Change("change", turn.Change);
        return float.IsNaN(turn.To) ? sheet.Add("clicks", 1, FactKind.Count) : sheet.Setting("from", OnTheDial(turn.From)).Setting("to", OnTheDial(turn.To));
    }

    public static string OnTheDial(float number) => Plain(number.ToString("0.##", CultureInfo.InvariantCulture));

    /// <summary>The number of a value on the garage screen without its unit, which stands on the card: "52" of "52.0 mm", "2.5" of "-2.5 deg". Null for "Soft" and "about 180 N/mm".</summary>
    private static string? NumberIn(string value)
    {
        var text = value.AsSpan().TrimStart("+-\u2212 ");
        var end = LengthOfNumber(text);
        // "3 clicks up" is a way and no value.
        return end == 0 || text[end..].TrimStart().StartsWith("click", StringComparison.Ordinal) ? null : Plain(text[..end].ToString());
    }

    /// <summary>How many letters at the beginning of a text are one number: 4 of "52.5 mm".</summary>
    public static int LengthOfNumber(ReadOnlySpan<char> text)
    {
        var end = 0;
        while (end < text.Length && (char.IsAsciiDigit(text[end]) || (text[end] == '.' && end + 1 < text.Length && char.IsAsciiDigit(text[end + 1])))) end++;
        return end;
    }

    private static string Plain(string number) => number.Contains('.', StringComparison.Ordinal) ? number.TrimEnd('0').TrimEnd('.') : number;

    /// <summary>What the runs say, in the words that they allow, with how much it is and how far a proof is away.</summary>
    /// <param name="worth">So many laps are still worth driving for a proof.</param>
    public static FactSheet Found(this FactSheet sheet, Evidence found, int worth = int.MaxValue)
    {
        sheet.Word("verdict", found.Verdict switch
        {
            Verdict.TooEarly => "early", Verdict.NotComparable => "not_comparable", Verdict.NoRealDifference => "same", Verdict.LeaningBetter => "leaning_better", Verdict.LeaningWorse => "leaning_worse",
            Verdict.LikelyBetter => "likely_better", Verdict.LikelyWorse => "likely_worse", _ => "proven",
        });
        if (found.Doubt != Doubt.None) sheet.Word("doubt", found.Doubt switch
        {
            Doubt.TooFewLaps => "too_few_laps", Doubt.TooFewSwitches => "too_few_swaps", Doubt.OtherWeather => "weather", Doubt.OtherTyres => "tyres", Doubt.OtherFuel => "fuel", Doubt.Traffic => "traffic",
            Doubt.StillLearning => "still_learning", Doubt.LapsVaryTooMuch => "laps_vary", _ => "older_game",
        });
        if (found.Verdict is not (Verdict.TooEarly or Verdict.NotComparable or Verdict.NoRealDifference) && !float.IsNaN(found.Gain))
            sheet.Add(found.Gain > 0 ? "better_by" : "worse_by", MathF.Abs(found.Gain), FactKind.SecondsPerLap, 1);
        return found.LapsMissing > 0 && found.LapsMissing <= worth ? sheet.Missing(found) : sheet;
    }

    /// <summary>So many laps are still missing for a proof. It is an estimate that goes up and down: above ten in steps of five.</summary>
    public static FactSheet Missing(this FactSheet sheet, Evidence found) => sheet.Add("missing", found.LapsMissing > 10 ? MathF.Round(found.LapsMissing / 5f) * 5 : found.LapsMissing, FactKind.Laps);

    /// <summary>One of the words of the list "say": what bothers him.</summary>
    public static string NameOf(Feeling feeling) => feeling switch
    {
        Feeling.Understeer => "understeer", Feeling.Oversteer => "oversteer", Feeling.Snappy => "snappy", Feeling.SlowToReact => "slow_to_react", Feeling.UnstableBraking => "unstable_braking", Feeling.LocksFront => "locks_front",
        Feeling.LocksRear => "locks_rear", Feeling.NoTraction => "no_traction", Feeling.Bottoms => "bottoms", Feeling.Bouncy => "bouncy", Feeling.NoGrip => "no_grip", Feeling.Better => "better", Feeling.Worse => "worse", Feeling.Same => "same", _ => "good",
    };

    public static string NameOf(FeelingPhase phase) => phase switch
    {
        FeelingPhase.Braking => "braking", FeelingPhase.Entry => "entry", FeelingPhase.Middle => "middle", FeelingPhase.Exit => "exit", FeelingPhase.Kerbs => "kerbs", FeelingPhase.Straight => "straight", _ => "",
    };

    /// <summary>What bothers him and where: the corner when he has named one, else the part of the corner.</summary>
    public static FactSheet Feel(this FactSheet sheet, Feeling feeling, FeelingPhase where)
    {
        if (feeling == Feeling.Good) return sheet;
        sheet.Block("feel").Word("what", NameOf(feeling));
        // It says where by itself.
        var isBraking = feeling is Feeling.UnstableBraking or Feeling.LocksFront or Feeling.LocksRear;
        return where == FeelingPhase.Everywhere || isBraking ? sheet : sheet.Word("phase", NameOf(where));
    }

    /// <summary>Where a change is felt first. Empty when nobody can say.</summary>
    public static string WhereToWatch(Area area) => area switch
    {
        Area.Wing or Area.RideHeight => "fast_corners", Area.Bars => "middle", Area.Differential => "throttle", Area.Springs => "slow_corners", Area.Dampers => "kerbs", Area.Alignment => "turn_in", Area.Brakes => "braking", Area.Cockpit => "exit", _ => "",
    };
}
