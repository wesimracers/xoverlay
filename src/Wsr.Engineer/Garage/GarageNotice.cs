using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Garage;

/// <summary>Something he says when the car stands. The driver has begun it, or it is the only thing going on: it uses up nothing of his share, and no brain finds other words for it.</summary>
internal abstract class GarageNotice(string kind) : Notice(kind)
{
    private long _number;

    public override bool InGarage => true;
    public override bool Counts => false;
    public override bool AnyWords => false;
    public override TalkLevel From(int urgency) => TalkLevel.Normal;

    /// <param name="lasts">Seconds after which it is old news.</param>
    protected void Say(RaceState race, string call, FactSheet facts, double lasts, int urgency = 1) =>
        Want(race, call, lasts, new CallSubject(-1, Event: new RaceEvent { Number = ++_number }) { Facts = facts }, urgency: urgency);
}
