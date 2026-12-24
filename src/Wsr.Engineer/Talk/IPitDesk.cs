using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Talk;

/// <param name="Facts">What it rests on, and what the card shows: the names "pit." of Words/Data.</param>
public sealed record PitProposal(PitOrder Order, FactSheet Facts);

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

/// <summary>Settings for the next stop. The engineer only proposes them: nothing is sent to the game before the driver has pressed. Fit for the race thread.</summary>
public interface IPitDesk
{
    /// <summary>False in games that take no such orders: then he only says the numbers.</summary>
    bool Supported { get; }

    PitDeskState State { get; }

    /// <summary>What <see cref="State"/> is about.</summary>
    PitProposal? Proposal { get; }

    /// <summary>Our steady clock when the state began.</summary>
    double Since { get; }

    void Propose(PitProposal proposal);

    void Confirm();

    void Dismiss();
}
