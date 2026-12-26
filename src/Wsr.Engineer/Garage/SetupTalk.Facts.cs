using Wsr.Core.Setup;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Garage;

/// <summary>What the brains get to know of the talk about the setup: where the test is, and what the driver was asked.</summary>
internal sealed partial class SetupTalk
{
    private const string Choices = "keep the new version, once more, or the setup from before";
    /// <summary>Letters.</summary>
    private const int MostOfHisWords = 600;

    /// <summary>Adds the block "test", and "trial" for a corner. Nothing when there is neither a plan nor a test.</summary>
    public void Tell(FactSheet picture)
    {
        picture.Block("test");
        // The AI reads his words in our language of complaints, so that it takes none of them for what it means elsewhere.
        if (lab.Words is { Count: > 0 } own) picture.Read("his_words_for_the_car", string.Join(", ", own.OrderByDescending(word => word.Uses).Select(word => $"{word.Word} = {GarageFacts.NameOf(word.Means)} {GarageFacts.NameOf(word.Where)}".TrimEnd())), MostOfHisWords);
        if (_word is { } puzzle) picture.Read("he_was_asked", $"what he means by {puzzle.Word}, for the front slides, the rear slides or something else", 120);
        else if (_asks != Asks.Nothing) picture.Word("he_was_asked", _asks switch
        {
            Asks.Feels => _seen.What == Feeling.Good ? "how the car feels, whether the front pushes or the rear steps out" : "whether he feels too that the rear steps out", Asks.Time => "how long he has for testing", Asks.Complaint => "what bothers him about the car", Asks.Where => EitherOr.For(_plan.Complaint ?? Feeling.Good, FeelingPhase.Everywhere)?.Question ?? "where it happens",
            Asks.Origin => "whether the setup is his own or a bought one", Asks.Offer => _plan.Sure is null ? "whether to begin the quick test" : "quick tests for a direction, or one change properly for a proof",
            Asks.Instead => Choices, _ => "in which corner",
        });
        if (_asks != Asks.Nothing && _plan.Minutes > 0) picture.Add("time", _plan.Minutes * 60, FactKind.Minutes);
        if (_asks != Asks.Nothing && _plan.Complaint is { } wants && wants != Feeling.Good) picture.Word("complaint", GarageFacts.NameOf(wants));
        if (_test is { } test) Tell(picture, test);
        if (_lab is { Trial: { } trial, TrialResult: { } result })
        {
            picture.Block("trial").Word("about", trial.Kind switch { TrialKind.Gear => "another gear", TrialKind.BrakePoint => "another brake point", _ => "a control in the cockpit" })
                .Add("usual_passes", result.First, FactKind.Count).Add("new_passes", result.Second, FactKind.Count);
            if (_lab.Corners.TryGetValue(trial.Corner, out var corner)) picture.Outside("corner", corner, 24);
        }
    }

    private static void Tell(FactSheet picture, TestForAi test)
    {
        picture.Word("phase", test.Phase switch
        {
            TestPhase.Load => "he changes the setup in the garage", TestPhase.Drive => "he drives the laps of this run", TestPhase.Ask => "he was asked how it feels against the run before", TestPhase.AskWhere => "he was asked where it happens",
            TestPhase.Choose when test.IsByFeel => "he likes the change, it stays, and he decides whether to try one more thing", TestPhase.Choose => $"he decides: {Choices}", _ => "the test is over",
        });
        if (test.Phase == TestPhase.AskWhere) picture.Word("he_was_asked", test.Question);
        picture.Add("run", test.Run, FactKind.Count).Add("of_runs", test.Runs, FactKind.Count).Outside("setup", test.Setup, 40).Add("done", test.Laps, FactKind.Laps).Add("wanted", test.LapsWanted, FactKind.Laps);
        if (test.IsByFeel) picture.Word("this_test", "goes by what he feels, one thing after the other, and proves nothing");
        if (test.IsWayBack) picture.Word("this_run_is", "the setup from before again, to compare");
        if (test.ToDo is null) picture.Word("numbers", "restricted, the list is on his screen");
        else if (!test.IsWhole) picture.ToDo(test.ToDo);
        if (test.Complaint != Feeling.Good) picture.Word("complaint", GarageFacts.NameOf(test.Complaint));
        if (test.Found is { } found) picture.Found(found);
        if (test.StopChanging) picture.Word("advice", "none of the changes helped, stop changing the car and look at the driving");
    }
}
