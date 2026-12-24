using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Notice = Wsr.Engineer.Talk.Notice;

namespace Wsr.Engineer.Garage;

/// <summary>
/// The engineer when the car stands: setup work, and the talk about the race that is over. The director asks it first when the driver says
/// something or presses a button, and speaks what it has to say like everything else. Belongs to one director, on the race thread.
/// </summary>
public sealed class GarageDesk
{
    private readonly SetupTalk _setup;

    public GarageDesk(SetupLab lab, Func<AppSettings> settings) => _setup = new SetupTalk(lab, settings);

    internal IReadOnlyList<Notice> Notices => [_setup];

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

    internal void BeginsToSpeak(RaceState race) => _setup.BeginsToSpeak(race);

    internal bool Handle(CommandKind command, RaceState race) => _setup.Handle(command, race);

    internal bool Take(GarageWords words, RaceState race, bool canThink) => _setup.Take(words, race, canThink);
}
