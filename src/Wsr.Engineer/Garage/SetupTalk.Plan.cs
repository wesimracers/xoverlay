using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Garage;

/// <summary>
/// The plan: how long there is, what bothers the driver and where, whose setup it is, and what is worth trying. One question after the
/// other, and never one that he has answered already. What the time can show is said before the first lap.
/// </summary>
internal sealed partial class SetupTalk
{
    /// <summary>Minutes: what is proposed when he has not said how long, and one press more or less.</summary>
    private const int UsualMinutes = 45, OneMore = 15;
    /// <summary>Minutes: "all evening". Later than that nobody drives like in the first hour.</summary>
    private const int LongEvening = 120;
    /// <summary>Minutes: more than this nobody has. A plan for so long holds everything that is worth trying.</summary>
    internal const int MostMinutes = 600;
    /// <summary>Changes on the card: the three to five that matter most.</summary>
    private const int MostIdeas = 5;
    /// <summary>Seconds. To prove a gain of more than this is no news: he would have felt it.</summary>
    private const float WorthProving = 1.2f;

    /// <summary>What was agreed so far. Null and 0 = not asked yet.</summary>
    private sealed class Plan
    {
        /// <summary>No test evening: he brings one thing after the other, see SetupTalk.Lead.cs.</summary>
        public bool IsLed;
        public int Minutes;
        public Feeling? Complaint;
        public FeelingPhase Where = FeelingPhase.Everywhere;
        public CornerSpeed? Speed;
        /// <summary>What a brain has told him to change first.</summary>
        public (string Setting, int More)? Chosen;
        /// <summary>He was asked where it is, and that is all he can say.</summary>
        public bool KnowsWhere, KnowsOrigin;
        /// <summary>He has heard that his time is too short.</summary>
        public bool IsShort;
        /// <summary>His own setups against each other instead of changes.</summary>
        public bool Setups;
        /// <summary>The setup that he was asked about, by its label: by the time he answers another one may be on the car.</summary>
        public string AskedAbout = "";
        public PlanForAi? Quick, Sure;
    }

    private Plan _plan = new();
    private int _longer;
    /// <summary>What he would try, for the card of this PC: values of a restricted setup may stand in it.</summary>
    private IReadOnlyList<CardStep> _ideas = [];
    /// <summary>What the manual of the car changes first, and then.</summary>
    private string _manual = "";
    private bool _isPlanning;

    private int PlannedMinutes => UsualMinutes + _longer;

    private void ForgetPlan() => (_plan, _longer, _isPlanning) = (new Plan(), 0, false);

    /// <summary>One of the buttons for tests, or that for "yes", is on the wheel.</summary>
    private static bool HasButtons(AppSettings settings) =>
        settings.Buttons.Has(CommandKind.Confirm, CommandKind.NextTestStep, CommandKind.BetterThanBefore, CommandKind.WorseThanBefore);

    private static HashSet<CommandKind> Assigned(AppSettings settings) =>
        [.. settings.Buttons.Always.Concat(settings.Buttons.Profiles.SelectMany(profile => profile.Mappings)).Where(mapping => mapping.On).Select(mapping => AppCommand.Parse(mapping.Action.Command).Kind)];

    /// <summary>Asks for the next thing that is missing. When nothing is, he says what he would do.</summary>
    private void GoOn(RaceState race, bool isNew = false)
    {
        _hasSpoken = true;
        if (race.Session.IsRace) Say("setup.race");
        else if (!_lab.IsReady) Say(("setup.no-car", _lab.Place.Car.Length == 0 ? Sheet() : race.Info.Sim switch
        {
            // It never shows a setup. LMU writes it down when the car leaves the garage.
            Sim.RFactor2 => Sheet().Word("seen", "never"), Sim.LeMansUltimate => Sheet().Word("seen", "outside"), _ => Sheet(),
        }));
        else if (_lab.IsFixed && _plan is not { IsLed: true, Complaint: not null }) Say("setup.fixed");
        else if (_plan is { IsLed: true, Complaint: { } bothers })
        {
            if (!_plan.KnowsWhere && _plan.Chosen is null && EitherOr.For(bothers, _plan.Where) is { } sides) Ask(race, Asks.Where, "test.when", SplitBy(sides));
            else WorkOnIt(race);
        }
        else if (_plan is { IsLed: true, Minutes: > 0 }) TakeTime(race);
        else if (_plan.Minutes == 0)
        {
            // What he has just told is heard, before he asks for the time.
            if (isNew && _plan.Complaint is { } heard && heard != Feeling.Good) Ask(race, Asks.Time, "setup.heard", Sheet().Feel(heard, _plan.Where));
            else Ask(race, Asks.Time, "setup.time");
        }
        else if (!_plan.Setups && _plan.Complaint is null) Ask(race, Asks.Complaint, "setup.complaint");
        else if (!_plan.Setups && !_plan.KnowsWhere && _plan.Chosen is null && EitherOr.For(_plan.Complaint!.Value, _plan.Where) is { } either) Ask(race, Asks.Where, "test.when", SplitBy(either));
        else if (!_plan.KnowsOrigin && _lab.OnCar is { Origin: SetupOrigin.Unknown, Label: var asked })
        {
            _plan.AskedAbout = asked;
            Ask(race, Asks.Origin, "setup.origin");
        }
        else Think(race);
    }

    /// <summary>What is worth trying on this car takes some thought: on the worker.</summary>
    private void Think(RaceState race)
    {
        Close();
        _isPlanning = true;
        var plan = _plan;
        var (minutes, complaint, where, speed, chosen) = (plan.Minutes, plan.Complaint ?? Feeling.Good, plan.Where, plan.Speed, plan.Chosen);
        race.InBackground(() =>
        {
            var quick = lab.Propose(plan.Setups, minutes, thorough: false, complaint, where, speed: speed, chosen: chosen);
            var sure = lab.Propose(plan.Setups, minutes, thorough: true, complaint, where, most: 1, speed: speed, chosen: chosen);
            // The list on the card holds more than fits into the evening.
            var most = lab.Propose(plan.Setups, MostMinutes, thorough: false, complaint, where, speed: speed, chosen: chosen);
            return (quick, sure, Ideas: most is null ? [] : (IReadOnlyList<CardStep>)[.. SetupLab.StepsOf(most).Take(MostIdeas)]);
        }, found =>
        {
            _isPlanning = false;
            // He has changed his mind meanwhile.
            if (plan != _plan) return;
            // What a long evening could prove is no promise for half an hour.
            (plan.Quick, plan.Sure) = (found.quick, found.sure is { Plan.SmallestGain: < WorthProving } ? found.sure : null);
            Offer(race, found.Ideas);
        }, () => _isPlanning = false);
    }

    private void Offer(RaceState race, IReadOnlyList<CardStep> ideas)
    {
        if (ideas.Count == 0)
        {
            Say(_plan.Setups ? "setup.no-other" : "setup.none");
            ForgetPlan();
            return;
        }
        if (_plan.Quick is not { } quick)
        {
            // He has no more than that.
            if (_plan.IsShort)
            {
                Later("setup.no-time");
                return;
            }
            (_plan.Minutes, _plan.IsShort) = (0, true);
            Ask(race, Asks.Time, "setup.time-short", Sheet().Add("least", _lab.LeastMinutes * 60, FactKind.Minutes));
            return;
        }
        var (first, time) = (Sheet(), Sheet());
        if (_plan.Sure is { } sure) time.Word("choice", "both").Add("smallest", sure.Plan.SmallestGain, FactKind.Seconds, 1);
        if (_plan.Setups) first.Word("setups", "yes");
        else
        {
            // What a plan tries: every second run is the way back. A change on a restricted setup has no name here, it stands on the card only.
            List<TestStep> turns = [.. quick.Plan.Steps.Where(step => step.Number % 2 == 0).DistinctBy(step => step.Setup)];
            time.Add("changes", turns.Count, FactKind.Count);
            if (turns is [{ Changes: [var change, ..] }, ..]) first.Change("change", change);
        }
        Ask(race, Asks.Offer, ("setup.first", first), ("setup.offer", time));
        _ideas = ideas;
        _manual = _plan.Setups ? "" : string.Join(", ", _lab.ManualOrder.Take(3));
    }

    /// <summary>He has agreed. From here on the lab leads, and this class says what it wants.</summary>
    private void Start(PlanForAi plan)
    {
        Close();
        _next.Clear();
        Drop();
        (_told, _test) = (Told.Nothing, null);
        lab.Start(plan);
    }

    private void Later(string call = "setup.later", FactSheet? facts = null)
    {
        if (_plan.IsLed)
        {
            EndLead(isLater: true);
            return;
        }
        Close();
        ForgetPlan();
        Say((call, facts ?? Sheet()));
    }
}
