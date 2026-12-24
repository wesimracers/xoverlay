using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// One area of knowledge about the running session. Modules run on the race thread in a fixed order, so a module may use
/// everything the ones before it worked out for the same frame. Rules: no allocation in <see cref="Update"/> on an ordinary
/// frame, no locks, no waiting, no files. Heavy work happens when something ends (a lap, a stop), not on every frame, and
/// what takes longer than a millisecond goes to <see cref="RaceState.InBackground"/>. A later module may be read too: its
/// numbers are one frame old, which does not matter for slow ones.
/// </summary>
public abstract class RaceModule(RaceState race)
{
    protected RaceState Race { get; } = race;
    protected Frame Frame => Race.Frame;
    protected RaceInfo Info => Race.Info;

    /// <summary>Forget the running session. What was learned about tracks, cars and the driver stays in the knowledge store.</summary>
    public abstract void Reset();

    /// <summary>A session begins and <see cref="Info"/> belongs to it: load what was learned earlier. Once per session, after settling, before the first <see cref="Update"/>.</summary>
    public virtual void Begin()
    {
    }

    /// <summary>
    /// Save what was learned; <see cref="Info"/> still belongs to the session it was learned in, the frame does not. Before a
    /// session is forgotten, when the game closes and when the app ends, so sometimes twice.
    /// </summary>
    public virtual void Store()
    {
    }

    /// <summary>Somebody else has taken this index: forget what was known about the car. Also called when a car appears for the first time.</summary>
    public virtual void Forget(int car)
    {
    }

    /// <summary>Takes in a new frame. Never called while the session is still settling after a reset.</summary>
    public abstract void Update();
}
