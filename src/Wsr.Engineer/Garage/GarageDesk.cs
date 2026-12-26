using Wsr.Core.History;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Notice = Wsr.Engineer.Talk.Notice;

namespace Wsr.Engineer.Garage;

/// <summary>
/// The engineer when the car stands: setup work, the talk about the race that is over, and the manual of the car. The director asks it first
/// when the driver says something or presses a button, and speaks what it has to say like everything else. Belongs to one director, on the race thread.
/// </summary>
public sealed class GarageDesk
{
    private readonly SetupTalk _setup;
    private readonly RaceTalk _race;
    private readonly ManualTalk _manual;
    private readonly GarageLookups _lookups;
    private readonly Func<AppSettings> _settings;

    /// <param name="manual">The text of a car's manual, empty when there is none. On the worker.</param>
    /// <param name="archive">The sessions that are over. Null: he does not talk about races.</param>
    public GarageDesk(SetupLab lab, Func<AppSettings> settings, ICarLibrary? cars = null, Func<CarOfManual, string>? manual = null, IRaceArchive? archive = null)
    {
        var textOf = manual ?? (static _ => "");
        _setup = new SetupTalk(lab, settings, () => _manual!.Card is not null);
        // One question at a time.
        _race = new RaceTalk(archive, settings, () => _setup.AsksForWord);
        _manual = new ManualTalk(textOf, settings, () => _setup.Card);
        // One thing at a time: while they test a setup he does not teach how to drive.
        Notices = [_race, _setup, _manual, new WheelNotice(() => _setup.IsAtWork), new ClickNotice(() => _setup.ClicksDoNotHelp && !_setup.IsAtWork)];
        _lookups = new GarageLookups(lab, cars ?? NoCars.Instance, textOf, _manual.Show, archive);
        _settings = settings;
        Knows = Knowledge.Everything with
        {
            Picture = Picture, Background = Background, CarSheet = race => _lookups.CarSheetOf(race.Info), LookUps = [.. Lookups.All, .. GarageLookups.All],
            LookUpAsync = LookUpAsync, HasGarage = true, Words = () => lab.Words,
        };
    }

    private FactSheet Picture(RaceState race, PictureRules rules)
    {
        var picture = _lookups.Beside(Knowledge.Everything.Picture(race, rules), _setup);
        _race.Tell(picture, race);
        return picture;
    }

    /// <summary>What hardly changes: beside the track and the car also the setup on it, his last sessions here, and what his overlays show him.</summary>
    private FactSheet Background(RaceState race, PictureRules rules)
    {
        var known = _lookups.OnTheCar(RacePicture.Seldom(race.OnScreen, rules), race.Info);
        _race.TellEarlier(known, race);
        if (_setup.KeepsTimesBack) known.Drop("earlier.own_best_lap_time");
        var shown = string.Join(", ", _settings().Overlays.Where(static overlay => overlay.Value.On).Select(static overlay => overlay.Key).Order(StringComparer.Ordinal));
        return shown.Length > 0 ? known.Block("program").Word("overlays_on_his_screen", shown) : known;
    }

    private async Task<FactSheet> LookUpAsync(ToolCall call, RaceState race, PictureRules rules, CancellationToken stop)
    {
        var feelsFirst = _setup.FeelsFirst;
        if (feelsFirst && GarageLookups.IsAboutTimes(call)) return GarageLookups.FeelFirst(new FactSheet(rules.Units, rules.Names));
        var sheet = await (_lookups.AnswerAsync(call, race, rules) ?? Knowledge.Everything.LookUpAsync(call, race, rules, stop)).ConfigureAwait(false);
        return feelsFirst ? GarageLookups.WithoutTimes(sheet) : sheet;
    }

    /// <summary>What the brains get to know and may ask: the race, and beside it the setup, the test that is running and the manual.</summary>
    public Knowledge Knows { get; }

    internal IReadOnlyList<Notice> Notices { get; }

    /// <summary>What stands on the card beside his words, a new one only when something has changed. For the screen of this PC only.</summary>
    public GarageCard Card => _manual.Card ?? _setup.Card;

    /// <summary>The four buttons for tests answer a question of his now, and the lab does not get them. Any thread.</summary>
    public bool TakesButtons => _setup.TakesButtons;

    /// <summary>Somebody writes down what the driver says. Without that he asks nothing that no button can answer.</summary>
    public bool Hears { get => _setup.Hears; set => _setup.Hears = _race.Hears = value; }

    internal bool WantsYes => _setup.WantsYes;

    /// <summary>He has asked something: then even "the rear" is an answer, and not a question about the car behind.</summary>
    internal bool Expects(RaceState race) => _setup.Expects || _race.IsAsking(race);

    /// <summary>First he feels, then he hears times: nothing about them by itself, and in a run with a new setup not when he asks either.</summary>
    internal bool KeepsTimesBack => _setup.KeepsTimesBack;
    internal bool FeelsFirst => _setup.FeelsFirst;

    /// <summary>He and the driver are in the middle of something: whatever else there is to say in the garage waits.</summary>
    internal bool IsAtWork(RaceState race) => _setup.IsAtWork || _race.IsAsking(race) || _race.Waits is not null;

    /// <summary>What he says to the last words or the last button at once.</summary>
    /// <remarks>A question comes last, or it is forgotten behind the numbers of the race.</remarks>
    internal IReadOnlyList<(string Call, FactSheet Facts)> TakeReplies() => _setup.AsksForWord ? [.. _race.TakeReplies(), .. _setup.TakeReplies()] : [.. _setup.TakeReplies(), .. _race.TakeReplies()];

    internal void BeginsToSpeak(RaceState race) => _setup.BeginsToSpeak(race);

    /// <summary>The driver has asked for quiet.</summary>
    internal void LeaveAlone() => _setup.LeaveAlone();

    internal bool Handle(CommandKind command, RaceState race) => _setup.Handle(command, race);

    internal bool Take(GarageWords words, RaceState race, bool canThink)
    {
        if (words.Any(Says.Manual))
        {
            _lookups.AskedForManual = race.Now;
            if (canThink) return false;
            _manual.Answer(words.Text, race);
            return true;
        }
        // "How was it?" "The rear was loose all race." That is noted, and then he hears the numbers.
        var isAsked = _race.IsAsking(race);
        // "Brutal." That was the race, and no word for the car.
        if (isAsked && words.About != GarageWords.Of.Car) words = words with { Puzzle = "" };
        if (!_setup.Take(words, race, canThink)) return _race.Take(words, race, canThink);
        if (isAsked && (words.HasComplaint || _setup.AsksForWord)) _race.TellNow(race);
        return true;
    }

    /// <summary>He has said how his car feels, and a brain answers him.</summary>
    internal void HasTold(GarageWords words, RaceState race) => _setup.HasTold(words, race);

    /// <summary>He has asked something that a brain answers.</summary>
    internal void IsInTalk(RaceState race) => _setup.IsInTalk(race);

    /// <summary>What nobody has understood, but he was asked something: "how was it?" gets no answer that a list of words could hold.</summary>
    internal bool TakeAnything(Heard heard, RaceState race, bool canThink)
    {
        var isUnsure = heard.Kind == HeardKind.Unsure;
        return _race.TakeAnything(race, isUnsure && canThink) || (isUnsure && !canThink && heard.Said.AsSpan().TrimEnd() is not [.., '?'] && _setup.TakeAnything(race));
    }

    /// <summary>The text about a session is ready.</summary>
    public void HasWritten() => _race.HasWritten = true;
}
