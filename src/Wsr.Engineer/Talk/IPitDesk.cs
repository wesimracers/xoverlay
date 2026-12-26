using Wsr.Core.Model;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Talk;

/// <param name="Facts">What it rests on, and what the card shows: the names "pit." of Words/Data.</param>
public sealed record PitProposal(PitOrder Order, FactSheet Facts)
{
    /// <summary>The driver has ordered it himself, by voice. It waits only some seconds for his yes, see <c>Director.Stop.cs</c>.</summary>
    public bool ByVoice { get; init; }
}

public enum PitDeskState : byte
{
    Nothing,
    /// <summary>On the card, waiting for the driver's press.</summary>
    Waiting,
    /// <summary>He has agreed. The game has not shown it yet.</summary>
    Sent,
    /// <summary>Read back from the game: the only state that may be called "set".</summary>
    Set,
    Failed,
}

/// <summary>Settings for the next stop. Nothing is sent to the game before the driver has said yes or pressed. Fit for the race thread.</summary>
public interface IPitDesk
{
    /// <summary>False in games that take no such orders, and for who has no button to agree with: then he only says the numbers.</summary>
    bool Supported { get; }

    /// <summary>The game takes orders for the stop.</summary>
    bool TakesOrders => Supported;

    PitDeskState State { get; }

    /// <summary>What <see cref="State"/> is about.</summary>
    PitProposal? Proposal { get; }

    /// <summary>What the game has made of the last one that was sent.</summary>
    PitOrderResult Result => PitOrderResult.Done;

    void Propose(PitProposal proposal);

    void Confirm();

    void Dismiss();
}
