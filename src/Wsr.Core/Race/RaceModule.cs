using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// One area of knowledge about the running session. Modules run on the race thread in a fixed order, so a module may use
/// everything the ones before it worked out for the same frame. Rules: no allocation in <see cref="Update"/> on an ordinary
/// frame, no locks, no waiting, no files. Heavy work happens when something ends (a lap, a stop), not on every frame.
/// </summary>
public abstract class RaceModule(RaceState race)
{
    protected RaceState Race { get; } = race;
    protected Frame Frame => Race.Frame;
    protected RaceInfo Info => Race.Info;

    /// <summary>Forget the running session. What was learned about tracks, cars and the driver stays in the knowledge store.</summary>
    public virtual void Reset()
    {
    }

    /// <summary>Somebody else has taken this index: forget what was known about the car. Also called when a car appears for the first time.</summary>
    public virtual void Forget(int car)
    {
    }

    /// <summary>Takes in a new frame. Never called while the session is still settling after a reset.</summary>
    public abstract void Update();
}
