using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Notice = Wsr.Engineer.Talk.Notice;

namespace Wsr.Engineer.Garage;

/// <summary>
/// The engineer when the car stands: setup work, and the talk about the race that is over. The director asks it first when the driver says
/// something or presses a button, and speaks what it has to say like everything else. Belongs to one director, on the race thread.
/// </summary>
public sealed class GarageDesk
{
    private readonly SetupTalk _setup;
    private readonly GarageLookups _lookups;

    /// <param name="manual">The text of a car's manual, empty when there is none. On the worker.</param>
    public GarageDesk(SetupLab lab, Func<AppSettings> settings, ICarLibrary? cars = null, Func<CarOfManual, string>? manual = null)
    {
        _setup = new SetupTalk(lab, settings);
        // One thing at a time: while they test a setup he does not teach how to drive.
        Notices = [_setup, new WheelNotice(() => _setup.IsAtWork), new ClickNotice(() => _setup.ClicksDoNotHelp && !_setup.IsAtWork)];
        _lookups = new GarageLookups(lab, cars ?? NoCars.Instance, manual ?? (static _ => ""));
        Knows = Knowledge.Everything with
        {
            Picture = (race, rules) => _lookups.Beside(RacePicture.Whole(race, rules), _setup), LookUps = [.. Lookups.All, .. GarageLookups.All],
            LookUpAsync = (call, race, rules, stop) => _lookups.AnswerAsync(call, race, rules) ?? Lookups.AnswerAsync(call, race, rules, stop), HasGarage = true,
        };
    }

    /// <summary>What the brains get to know and may ask: the race, and beside it the setup, the test that is running and the manual.</summary>
    public Knowledge Knows { get; }

    internal IReadOnlyList<Notice> Notices { get; }

    /// <summary>What stands on the card beside his words. For the screen of this PC only.</summary>
    public GarageCard Card => _setup.Card;

    /// <summary>The four buttons for tests answer a question of his now, and the lab does not get them. Any thread.</summary>
    public bool TakesButtons => _setup.TakesButtons;

    /// <summary>Somebody writes down what the driver says. Without that he asks nothing that no button can answer.</summary>
    public bool Hears { get => _setup.Hears; set => _setup.Hears = value; }

    internal bool WantsYes => _setup.WantsYes;

    /// <summary>First he feels, then he hears times.</summary>
    internal bool KeepsTimesBack => _setup.KeepsTimesBack;

    internal bool IsAtWork => _setup.IsAtWork;

    /// <summary>What he says to the last words or the last button at once.</summary>
    internal IReadOnlyList<(string Call, FactSheet Facts)> TakeReplies() => _setup.TakeReplies();

    internal void BeginsToSpeak(RaceState race) => _setup.BeginsToSpeak(race);

    internal bool Handle(CommandKind command, RaceState race) => _setup.Handle(command, race);

    internal bool Take(GarageWords words, RaceState race, bool canThink)
    {
        if (words.Any(Says.Manual)) _lookups.AskedForManual = race.Now;
        return _setup.Take(words, race, canThink);
    }
}
