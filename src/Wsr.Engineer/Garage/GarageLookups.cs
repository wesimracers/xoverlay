using System.Text;
using System.Text.Json;
using Wsr.Core.History;
using Wsr.Core.Manuals;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Garage;

/// <summary>
/// What a brain gets to know about the setup, a running test and the manual. The lab has put away everything of a restricted setup before it
/// comes here. The text of a manual leaves this PC only when the driver has asked what the manual says.
/// </summary>
/// <param name="show">Puts the passage that was found on the driver's screen.</param>
internal sealed class GarageLookups(SetupLab lab, ICarLibrary cars, Func<CarOfManual, string> manual, Action<ManualSection> show, IRaceArchive? archive)
{
    // private const string SetupName = "get_setup", ManualName = "read_manual";  // 261226-201731 CLA
    private const string SetupName = "get_setup", ManualName = "read_manual", OfTheGame = "compare_game_setups";  // 261226-201731 CLA
    // private const int MostResults = 6, MostIdeas = 5, MostFelt = 6, LongestSection = 1400;  // 261226-201731 CLA
    private const int MostRows = 40, MostNames = 30, MostResults = 6, MostIdeas = 5, MostFelt = 6, LongestSection = 1400;  // 261226-201731 CLA
    /// <summary>Seconds after he has named the manual in which it may be read for him.</summary>
    private const double AskedWithin = 90;

    private static readonly (string Name, Feeling Feeling)[] Complaints = [("none", Feeling.Good), .. new[]
    {
        Feeling.Understeer, Feeling.Oversteer, Feeling.Snappy, Feeling.SlowToReact, Feeling.UnstableBraking, Feeling.LocksFront, Feeling.LocksRear, Feeling.NoTraction, Feeling.Bottoms, Feeling.Bouncy, Feeling.NoGrip,
    }.Select(feeling => (GarageFacts.NameOf(feeling), feeling))];

    private static readonly (string Name, FeelingPhase Phase)[] Phases = [("everywhere", FeelingPhase.Everywhere), .. new[]
    {
        FeelingPhase.Braking, FeelingPhase.Entry, FeelingPhase.Middle, FeelingPhase.Exit, FeelingPhase.Kerbs, FeelingPhase.Straight,
    }.Select(phase => (GarageFacts.NameOf(phase), phase))];

    private static readonly (string Name, CornerSpeed? Speed)[] Speeds = [("all", null), ("slow", CornerSpeed.Slow), ("medium", CornerSpeed.Medium), ("fast", CornerSpeed.Fast)];

    /// <summary>Always the same list in the same order, so the services can cache it.</summary>
    public static IReadOnlyList<ToolSpec> All { get; } =
    [
        Lookups.Tool(SetupName, "The setup: what is on the car, what is worth changing against a complaint and why, what the tests of all evenings have shown, what he felt and whether the data shows it too.",
            Lookups.Choice("about", "", "setup_on_the_car", "what_to_change", "test_results", "what_he_felt"),
            Lookups.Choice("complaint", "For what_to_change.", [.. Complaints.Select(one => one.Name)]), Lookups.Choice("where", "Of the corner.", [.. Phases.Select(one => one.Name)]),
            Lookups.Choice("corners", "How fast the corners are in which it bothers him, his turn in \"turn\" says it too. In slow ones other things help than in fast ones.", [.. Speeds.Select(one => one.Name)])),
        Lookups.Tool(ManualName, "What the official manual of his car says about one thing. Only when he asks for the manual. Answer in two sentences and name the page.",
            Lookups.Text("about", "In English, the words of a setup sheet: third spring, brake bias.")),
        Lookups.Tool(OfTheGame, "The setups that iRacing itself offers (ringmeister, fixed, baseline, high_downforce_sprint and so on), car beside car, as he has had them on. For \"which cars have TC 3 in ringmeister?\" or \"which GT3 has the most wing in fixed?\", also before a race and about cars he does not sit in.",
            Lookups.Text("setup", "Its name, empty = which ones are known."), Lookups.Text("setting", "In English: traction control, ABS, brake bias, rear wing, front spring. Empty = the first four of these."), Lookups.Text("car", "A car or a class such as GT3, empty = all.")),
        PastRaceTalk.PartOfIt,
    ];

    public static Feeling FeelingOf(string name) => Array.Find(Complaints, one => one.Name == Plain(name)) is { Name: not null } known ? known.Feeling : Feeling.Good;

    public static FeelingPhase PhaseOf(string name) => Array.Find(Phases, one => one.Name == Plain(name)) is { Name: not null } known ? known.Phase : FeelingPhase.Everywhere;

    public static IEnumerable<string> FeelingNames => Complaints.Select(one => one.Name);
    public static IEnumerable<string> PhaseNames => Phases.Select(one => one.Name);

    private static string Plain(string name) => name.Trim().Replace(' ', '_').Replace('-', '_').ToLowerInvariant();

    private (CarFacts? Car, string Text) _sheet;

    /// <summary>He has asked for the manual, on the steady clock.</summary>
    public double AskedForManual { get; set; } = double.NegativeInfinity;

    /// <summary>On the race thread. Null when this is none of ours.</summary>
    public Task<FactSheet>? AnswerAsync(ToolCall call, RaceState race, PictureRules rules)
    {
        if (PastRaceTalk.IsOurs(call)) return PastRaceAsync(call, race, rules);
        // if (call.Name is not (SetupName or ManualName)) return null;  // 261226-201731 CLA
        if (call.Name is not (SetupName or ManualName or OfTheGame)) return null;  // 261226-201731 CLA
        if (!AiJson.TryParse(Encoding.UTF8.GetBytes(call.ArgumentsJson), out var asked)) asked = default;
        var sheet = new FactSheet(rules.Units, rules.Names);
        var info = race.Info;
        var mayRead = race.Now - AskedForManual < AskedWithin;
        return Task.Run(() =>
        {
            try
            {
                if (call.Name == OfTheGame) OwnOfTheGame(sheet, asked);
                // if (call.Name == ManualName) Manual(sheet, info, asked.Text("about"), mayRead);  // 261226-201731 CLA
                else if (call.Name == ManualName) Manual(sheet, info, asked.Text("about"), mayRead);  // 261226-201731 CLA
                else Setup(sheet, info, asked);
            }
            catch (Exception error)
            {
                Log.Error("look-up " + call.Name, error);
                sheet = DidNotWork(rules);
            }
            return sheet;
        });
    }

    private Task<FactSheet> PastRaceAsync(ToolCall call, RaceState race, PictureRules rules)
    {
        // var found = new TaskCompletionSource<FactSheet>(TaskCreationOptions.RunContinuationsAsynchronously);  // 261227-120102 CLA
        // removed  261227-120102 CLA
        var here = race.Info;
        // race.InBackground(() => PastRaceTalk.Find(archive, call, rules, here), found.SetResult, () => found.TrySetResult(DidNotWork(rules)));  // 261227-120102 CLA
        // removed  261227-120102 CLA
        // Not through the race: when the session changes meanwhile, that forgets what it has not heard of yet, and he would wait for ever.
        // return found.Task;  // 261227-120102 CLA
        return Task.Run(() =>  // 261227-120102 CLA
        {
            try
            {
                return PastRaceTalk.Find(archive, call, rules, here);
            }
            catch (Exception error)
            {
                Log.Error("look-up " + call.Name, error);
                return DidNotWork(rules);
            }
        });
    }

    /// <summary>What is known about his car, empty when that is nothing. It is written once and then only given out: with every question the same, or the services could not keep it.</summary>
    public string CarSheetOf(RaceInfo info)
    {
        if (cars.Find(info.PlayerCar.Path) is not { } car) return "";
        if (!ReferenceEquals(_sheet.Car, car)) _sheet = (car, CarSheet.Of(car));
        return _sheet.Text;
    }

    private static FactSheet DidNotWork(PictureRules rules) => new FactSheet(rules.Units, rules.Names).Block("problem").Word("did_not_work", "This look-up did not work. Answer from what you have and what you know yourself.");

    /// <summary>The setup that is on the car, with its values where they may be told.</summary>
    public FactSheet OnTheCar(FactSheet sheet, RaceInfo info)
    {
        Setup(sheet, info, default);
        return sheet;
    }

    private void Setup(FactSheet sheet, RaceInfo info, JsonElement asked)
    {
        var known = lab.ForAi();
        sheet.Block("setup");
        if (!known.IsReady)
        {
            sheet.Word("known", "no");
            return;
        }
        // if (known.IsFixed) sheet.Word("fixed_by_the_series", "yes");  // 261227-120102 CLA
        if (known.IsFixed) sheet.Word("fixed_by_the_series", "yes").Word("he_can_change", "only the brake bias. Never tell him to change TC, ABS or anything else on this setup.");  // 261227-120102 CLA
        if (known.OnCar is { } onCar)
        {
            sheet.Outside("on_the_car", onCar.Label, 40).Word("origin", onCar.Origin.ToString().ToLowerInvariant());
            if (onCar.IsRestricted) sheet.Word("numbers", "restricted: you do not get them. The lists are on his screen.");
        }
        else sheet.Word("numbers", "the game does not show them");
        switch (asked.Text("about"))
        {
            case "what_to_change": Ideas(sheet, info, known, FeelingOf(asked.Text("complaint")), PhaseOf(asked.Text("where")), Array.Find(Speeds, one => one.Name == Plain(asked.Text("corners"))).Speed); break;
            case "test_results": Results(sheet, known); break;
            case "what_he_felt": Felt(sheet, known); break;
            default:
                sheet.Block("values");
                // Left and right are nearly always alike: then one line is enough.
                foreach (var alike in (known.OnCar?.Settings ?? []).Where(setting => setting.Id.Length > 0).GroupBy(setting => Key(setting.Id) + (setting.IsReading ? "_shown" : "")))
                {
                    var values = alike.Select(setting => setting.Value).ToList();
                    if (values.TrueForAll(value => value == values[0])) sheet.Setting(alike.Key, values[0]);
                    else foreach (var setting in alike.Index()) sheet.Setting($"{alike.Key}_{(values.Count == 2 ? setting.Index == 0 ? "left" : "right" : setting.Index + 1)}", setting.Item.Value);
                }
                break;
        }
    }

    private static string Key(string id) => id.Replace('-', '_');

    /// <summary>The same list that the engineer proposes himself, with its values as the garage shows them. What each of it does stands in the sheet of his car.</summary>
    private void Ideas(FactSheet sheet, RaceInfo info, LabForAi known, Feeling complaint, FeelingPhase where, CornerSpeed? speed)
    {
        sheet.Feel(complaint, where);
        var plan = lab.Propose(setups: false, SetupTalk.MostMinutes, thorough: false, complaint, where, speed: speed);
        List<TestStep> steps = [.. (plan?.Plan.Steps ?? []).Where(step => step.Number % 2 == 0).DistinctBy(step => step.Setup).Take(MostIdeas)];
        var car = cars.Find(info.PlayerCar.Path);
        var others = OnTheOtherHand(car, known, complaint, where, [.. steps.SelectMany(step => step.Changes).Select(change => change.SettingId)]);
        if (others.Count > 0)
        {
            sheet.Block("also").Word("helps", string.Join(", ", others.Select(one => $"{(one.More > 0 ? "stiffer" : "softer")} {Key(one.Id)}"))).Word("but", "which way their numbers go nobody knows on this car: he has to look or to try");
            if (steps is [{ Changes: [var first, ..] }, ..] && IsBetterFirst(car, others[0].Id, first, speed)) sheet.Word("is", "the better first try, before change_1");
        }
        if (steps.Count == 0 && others.Count == 0) sheet.Block("change").Word("known", "none that helps against that on this car");
        foreach (var (number, step) in steps.Index())
        {
            sheet.Block($"change_{number + 1}");
            if (step.Changes.Count == 0)
            {
                sheet.Word("numbers", "restricted, the list is on his screen");
                break;
            }
            var main = step.Changes[0];
            sheet.Change("change", main).Word("setting", Key(main.SettingId)).Setting("from", main.From).Setting("to", main.To);
            if (step.Changes.Count > 1) sheet.Word("goes_with", InWords(step.Changes.Skip(1)));
            sheet.Read("pay_attention_to", step.Feel, 120);
        }
        Suiting(sheet, known);
        if (known.ManualOrder.Count > 0) sheet.Block("manual").Word("order", string.Join(", ", known.ManualOrder.Take(MostIdeas)));
    }

    /// <summary>
    /// What would help as well, but which way its number goes on this car nobody has written down: the clicks of a bar, for example. The app itself never proposes such a thing. A brain may
    /// say what it shall do, and that he has to find the way.
    /// </summary>
    private static List<(string Id, int More)> OnTheOtherHand(CarFacts? car, LabForAi known, Feeling complaint, FeelingPhase where, HashSet<string> offered)
    {
        var facts = car?.Settings ?? [];
        var there = (known.OnCar?.Settings ?? []).Where(setting => setting.Id.Length > 0 && !setting.IsReading).Select(setting => setting.Id).Concat(facts.Select(setting => setting.Id)).Distinct();
        return [.. there.Where(id => !offered.Contains(id) && (facts.FirstOrDefault(setting => setting.Id == id)?.Amount ?? Direction.Unknown) == Direction.Unknown && IsInClicks(id))
            .Select(id => (Id: id, More: SetupLab.Helps(id, complaint, where, car))).Where(one => one.More != 0).OrderBy(one => PlaceOf(car, one.Id))];

        // What has a real unit is no riddle: N/mm, millimetres and degrees go the same way on every car.
        static bool IsInClicks(string id) => id.EndsWith("-bar", StringComparison.Ordinal) || id.EndsWith("-bump", StringComparison.Ordinal) || id.EndsWith("-rebound", StringComparison.Ordinal);
    }

    /// <summary>Bars before springs, as the car wants to be tried, and in slow corners before wing and heights.</summary>
    private static bool IsBetterFirst(CarFacts? car, string id, SettingChange first, CornerSpeed? speed) =>
        first.Area is Area.Wing or Area.RideHeight && speed is CornerSpeed.Slow or CornerSpeed.Fast ? speed == CornerSpeed.Slow : PlaceOf(car, id) < PlaceOf(car, first.SettingId);

    private static int PlaceOf(CarFacts? car, string id)
    {
        for (var place = 0; place < car?.TestOrder.Count; place++) if (car.TestOrder[place] == id) return place;
        return int.MaxValue;
    }

    private static void Results(FactSheet sheet, LabForAi known)
    {
        sheet.Outside("compared_with", known.Reference, 40);
        Suiting(sheet, known);
        foreach (var (number, result) in known.Results.Take(MostResults).Index())
        {
            sheet.Block($"result_{number + 1}").Outside("setup", result.Setup, 40).Found(result.Time);
            if (result.Changes is { Count: > 0 } changes) sheet.Word("differs_in", InWords(changes.Where(change => !change.IsReading).Take(MostResults)));
        }
        foreach (var (number, tried) in (known.Test?.Tried ?? []).Take(MostResults).Index()) sheet.Block($"tried_{number + 1}").Outside("setup", tried.Setup, 40).Found(tried.Found);
        foreach (var (number, click) in known.Clicks.TakeLast(MostResults).Index())
            sheet.Block($"click_{number + 1}").Word("control", click.Control.ToString()).Add("lap", click.Lap, FactKind.LapNumber).Found(OfClick(click));
    }

    /// <summary>The balance with which he was the better one in a race, from his own comparisons in this car on all tracks.</summary>
    private static void Suiting(FactSheet sheet, LabForAi known)
    {
        if (known.Suits is { IsKnown: true } suits) sheet.Block("suits_him").Word("better_for_a_race", $"the setup with {(suits.IsMore ? "more" : "less")} understeer").Add("times", suits.Times, FactKind.Count).Add("of", suits.Of, FactKind.Count);
    }

    /// <summary>The game's own setups of all cars that he has ever had on. What is missing he has to load once: no program can read it before.</summary>
    private void OwnOfTheGame(FactSheet sheet, JsonElement asked)
    {
        var (known, name) = (lab.FromTheGame, asked.Text("setup"));
        var rows = name.Length == 0 ? [] : known.Table(name, asked.Text("setting"), asked.Text("car"));
        sheet.Block("game_setups");
        if (rows.Count == 0)
        {
            var names = known.Names();
            sheet.Word("known", names.Count == 0 ? "none yet" : "none under this name, or not in such a car").Word("how_to_get_one", "he loads it once in that car with this app open, then it is known for good");
            if (names.Count > 0) sheet.Word("known_are", string.Join(", ", names.Take(MostNames).Select(static one => $"{one.Name} in {one.Cars} cars")));
            return;
        }
        sheet.Add("cars", rows.Select(static row => row.Car).Distinct().Count(), FactKind.Count).Word("all_other_cars", "not known: he has not loaded it there yet");
        foreach (var (number, row) in rows.Take(MostRows).Index())
        {
            sheet.Block($"game_setup_{number + 1}").Outside("model", row.Car, 40);
            if (row.Class.Length > 0) sheet.Outside("class", row.Class, 24);
            sheet.Outside("setup", row.Setup, 40);
            foreach (var value in row.Values) sheet.Setting(Key(value.Id), value.Value);
            if (row.IsOlder) sheet.Word("may_have_changed", $"seen on {row.Seen:d MMMM yyyy} with an older version of the game");
        }
    }

    private static string InWords(IEnumerable<SettingChange> changes) => string.Join("; ", changes.Select(change => $"{change.Name}: {change.From} to {change.To}"));

    /// <summary>What one click in the cockpit brought.</summary>
    public static Evidence OfClick(ClickEffect click) => Evidence.Nothing with { Gain = click.Gain, Verdict = click.Verdict };

    private static void Felt(FactSheet sheet, LabForAi known)
    {
        foreach (var (number, check) in known.Feelings.TakeLast(MostFelt).Index())
        {
            sheet.Block($"felt_{number + 1}").Word("what", GarageFacts.NameOf(check.Note.Feeling)).Word("data_shows_it", check.Agrees switch { true => "yes", false => "no", _ => "cannot tell" });
            if (check.Note.Phase != FeelingPhase.Everywhere) sheet.Word("phase", GarageFacts.NameOf(check.Note.Phase));
            if (known.Corners.TryGetValue(check.Note.Corner, out var corner)) sheet.Outside("corner", corner, 24);
        }
        foreach (var (number, words) in known.Said.TakeLast(MostFelt).Index()) sheet.Block($"said_{number + 1}").Outside("setup", words.Setup, 40).Outside("his_words", words.Note.Words, 120);
        var (right, all) = (known.Scores.Sum(score => score.Right), known.Scores.Sum(score => score.Asked));
        if (all > 0) sheet.Block("feeling").Add("right", right, FactKind.Count).Add("asked", all, FactKind.Count);
    }

    private void Manual(FactSheet sheet, RaceInfo info, string about, bool mayRead)
    {
        sheet.Block("manual");
        if (!mayRead)
        {
            sheet.Word("text", "not given: he has not asked what the manual says");
            return;
        }
        var text = manual(new CarOfManual(info.PlayerCar.Path, info.PlayerCar.Name));
        if (text.Length == 0)
        {
            sheet.Word("text", "there is no manual for this car");
            return;
        }
        // The brain translates what he has asked for.
        var found = ManualTalk.Passages(text, about, Language.English);
        if (found.Count == 0) sheet.Word("text", "nothing found under these words");
        else if (found[0].IsNamed && !ManualTalk.IsAboutPressure(found[0].Section)) show(found[0].Section);
        foreach (var (number, (section, isNamed)) in found.Index())
        {
            sheet.Block(number == 0 ? "manual" : $"manual_{number + 1}").Add("page", section.Page, FactKind.Count).Read("title", section.Title, 60);
            if (!isNamed) sheet.Word("fits", "only near: no section has that name");
            if (ManualTalk.IsAboutPressure(section)) sheet.Word("text", "about tyre pressures: only tell him the page");
            else Section(sheet, section, number == 0 ? "manual" : $"manual_{number + 1}");
        }
    }

    /// <summary>Its text, in which every number has a name: like all others the numbers of the manual are only spoken through these, "from {manual.n1} to {manual.n2}".</summary>
    private static void Section(FactSheet sheet, ManualSection section, string block)
    {
        var text = new StringBuilder(LongestSection);
        List<string> numbers = [];
        for (var at = 0; at < section.Text.Length && text.Length < LongestSection;)
        {
            var end = at + GarageFacts.LengthOfNumber(section.Text.AsSpan(at));
            var isAlone = end > at && (at == 0 || !char.IsLetterOrDigit(section.Text[at - 1])) && (end == section.Text.Length || !char.IsLetter(section.Text[end]));
            if (!isAlone)
            {
                text.Append(section.Text[at]);
                at = Math.Max(end, at + 1);
                continue;
            }
            var number = section.Text[at..end];
            if (!numbers.Contains(number)) numbers.Add(number);
            text.Append(block).Append(".n").Append(numbers.IndexOf(number) + 1);
            at = end;
        }
        sheet.Read("text", text.ToString(), LongestSection);
        foreach (var (index, number) in numbers.Index()) sheet.Setting($"n{index + 1}", number);
    }

    // ---- what goes to a brain with every question ----

    /// <summary>The running test in a few lines, and the question that is open. As long as he has not said how it felt, no lap time of his leaves this sheet.</summary>
    public FactSheet Beside(FactSheet picture, SetupTalk talk)
    {
        talk.Tell(picture);
        return talk.KeepsTimesBack ? WithoutTimes(picture) : picture;
    }

    /// <summary>Everything in it says how quick he was.</summary>
    public static bool IsAboutTimes(ToolCall call) =>
        call.Name is "list_laps" or "get_driving" or Lookups.CompareTarget || (call.Name == SetupName && AiJson.TryParse(Encoding.UTF8.GetBytes(call.ArgumentsJson), out var asked) && asked.Text("about") == "test_results");

    /// <summary>Takes out how quick he was: his lap times, whether one of them was his best, where he loses time, and how far he is away from his target lap.</summary>
    public static FactSheet WithoutTimes(FactSheet sheet)
    {
        static string BlockOf(in Fact fact) => fact.Path[..(fact.Path.IndexOf('.', StringComparison.Ordinal) + 1)];
        // His rows in a list say whose they are.
        var his = sheet.Facts.Where(fact => fact.Text == "me" && fact.Path.Split('.') is [_, "who" or "is"]).Select(fact => BlockOf(fact)).Append("me.").ToHashSet();
        // "Your best lap" is an answer too.
        var tells = sheet.Facts.Where(fact => fact.Text is "own_best_lap" or "fastest_lap_of_the_class" or "became_faster" or "became_slower").Select(fact => BlockOf(fact)).Where(his.Contains).ToHashSet();
        // His laps, his sectors, and where he loses against himself, the others and the target lap.
        string[] about = ["lap_", Blocks.LastLapAgainst, "sector_", "corner.", "corner_", "leaders", Blocks.AgainstTarget, "target_corner"];
        // foreach (var fact in sheet.Facts.Where(fact => tells.Contains(BlockOf(fact)) || about.Any(name => fact.Path.StartsWith(name, StringComparison.Ordinal)) || (his.Contains(BlockOf(fact))  // 261226-201731 CLA
        foreach (var fact in sheet.Facts.Where(fact => tells.Contains(BlockOf(fact)) || about.Any(name => fact.Path.StartsWith(name, StringComparison.Ordinal)) || fact.Path.Contains(".usual_sector_", StringComparison.Ordinal) || (his.Contains(BlockOf(fact))  // 261226-201731 CLA
            && (fact.Kind is FactKind.LapTime or FactKind.SecondsPerLap || fact.Path[BlockOf(fact).Length..] is "last_lap_is_best" or "has_fastest_lap" or "pace_trend"))).ToList()) sheet.Drop(fact.Path);
        return FeelFirst(sheet);
    }

    public static FactSheet FeelFirst(FactSheet sheet) => sheet.Block("test").Word("lap_times", "not given now: he shall say how it feels first");
}

/// <summary>Whose manual is wanted.</summary>
public readonly record struct CarOfManual(string Path, string Name);
