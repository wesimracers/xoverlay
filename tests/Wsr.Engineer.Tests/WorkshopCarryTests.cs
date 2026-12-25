using Wsr.Core.Ui.Pages;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Workshop;

namespace Wsr.Engineer.Tests;

/// <summary>An update has come. What was changed for him goes into the new version by itself, and what does not fit any more an AI makes again.</summary>
public sealed class WorkshopCarryTests : WorkshopEvening
{
    /// <summary>His program: three rows in the first file, and a line of his own in the third one.</summary>
    private async Task<WorkshopDesk> ChangedTwiceAsync()
    {
        var one = await AfterAsync(Desk(), "rows = 2", "rows = 3", "Three rows.");
        _brain.Says(Change("two\\n", "TWO\\n", File3), Call("done", "\"words\":\"A big two.\",\"changed\":true"));
        one.Order("A big two", withReport: false);
        await one.Work;
        one.Check();
        _builtBefore = _tools.Built;
        return Desk(number: 2);
    }

    private int _builtBefore;

    /// <summary>How often something was built since the update.</summary>
    private int Built => _tools.Built - _builtBefore;

    /// <summary>So many seconds pass while the app stands there.</summary>
    private static async Task Pass(WorkshopDesk desk, int seconds = 25)
    {
        for (var i = 0; i < seconds; i++)
        {
            desk.Check();
            await desk.Work;
        }
    }

    private int Started => int.Parse(_taken[^1].Split(' ')[1]);

    [Fact]
    public async Task What_was_changed_goes_into_the_new_version_by_itself()
    {
        using var before = await ChangedTwiceAsync();
        var (asked, taken) = (_brain.Asked.Count, _taken.Count);
        NewVersion(c: "zero\none\ntwo\nthree\nfour\nFIVE\nsix\n");
        using var updated = Desk(commit: Update);
        // Until then he has the update as everybody has it, and he is told so.
        Assert.StartsWith("This is 1.4.0 as everybody has it. What was changed for you is not in it yet: \"Three rows.\", \"A big two\". That goes in by itself now", updated.Said, StringComparison.Ordinal);
        await Pass(updated);
        Assert.Equal((asked, taken + 1, 2), (_brain.Asked.Count, _taken.Count, Built));
        Assert.Equal(("rows = 3;\n", "zero\none\nTWO\nthree\nfour\nFIVE\nsix\n"), (Source, Now(File3)));

        using var next = Desk(Started, Update);
        Assert.Equal(("Your 2 changes are in 1.4.0 now.", null), (next.Said, next.Fresh));
        Assert.Equal([("A big two", false), ("Three rows.", false)], next.Changes.Select(static change => (change.Wish, change.IsBack || change.IsGone)));
        // Nothing is left to do, and all goes on as before: the last one can be taken out.
        await Pass(next);
        Assert.Equal(taken + 1, _taken.Count);
        next.Undo();
        await next.Work;
        Assert.Equal(("rows = 3;\n", "zero\none\ntwo\nthree\nfour\nFIVE\nsix\n"), (Source, Now(File3)));
        // And the next update finds them in the new place.
        NewVersion("// new\nrows = 2;\n", c: "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        using var second = Desk(commit: Commit);
        Assert.Contains("A big two", second.Said, StringComparison.Ordinal);
    }

    /// <summary>Somebody else has changed the same line. The AI gets his words and what it was, and the others go in without it.</summary>
    [Fact]
    public async Task What_does_not_fit_any_more_an_AI_makes_again()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion("rows = 5;\n");
        using var updated = Desk(commit: Update);
        Changes("rows = 5", "rows = 6", "One row more than everybody.");
        await Pass(updated);
        var order = _brain.Asked[^1].History;
        Assert.Equal("Three rows.", Assert.Single(order.OfType<DriverSaid>()).Text);
        Assert.All(["This source is newer", "-rows = 2;", "+rows = 3;"], part => Assert.Contains(part, Assert.Single(order.OfType<RaceFacts>()).Json, StringComparison.Ordinal));
        Assert.Equal(("rows = 6;\n", "one\nTWO\nthree\nfour\nfive\nsix\n"), (Source, Now(File3)));
        using var next = Desk(Started, Update);
        Assert.Equal(["A big two.", "One row more than everybody."], next.Changes.Select(static change => change.Words));
        Assert.Contains("+rows = 6;", File.ReadAllText(Path.Combine(_folder, "changes", $"{next.Changes[1].Number}", "change.patch")), StringComparison.Ordinal);
    }

    /// <summary>The lines go together, and still it cannot be built: what he uses has another name now.</summary>
    [Fact]
    public async Task What_cannot_be_built_any_more_an_AI_makes_again()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion(b: "height = 1;\n");
        _tools.Compiler = static source => source.Contains("rows = 3", StringComparison.Ordinal) && source.Contains("height", StringComparison.Ordinal) ? "error CS0103" : "";
        using var updated = Desk(commit: Update);
        Changes("rows = 2", "rows = 4", "Four rows.");
        await Pass(updated);
        Assert.Equal(("rows = 4;\n", "one\nTWO\nthree\nfour\nfive\nsix\n"), (Source, Now(File3)));
        Assert.Equal(["A big two.", "Four rows."], Desk(Started, Update).Changes.Select(static change => change.Words));
    }

    [Fact]
    public async Task What_the_new_version_does_by_itself_is_no_change_any_more()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion("rows = 3;\n");
        using var updated = Desk(commit: Update);
        await Pass(updated);
        using var next = Desk(Started, Update);
        Assert.Equal("Your change is in 1.4.0 now: A big two. What did not go in: \"Three rows.\": 1.4.0 does it by itself.", next.Said);
        Assert.Equal(["A big two."], next.Changes.Select(static change => change.Words));
    }

    /// <summary>Without an AI the rest goes in, and he learns which one is missing. The button for it stays.</summary>
    [Fact]
    public async Task When_nobody_can_adapt_it_he_is_told_which_one_is_missing()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion("rows = 5;\n");
        _hasAi = false;
        using var updated = Desk(commit: Update);
        await Pass(updated);
        using var next = Desk(Started, Update);
        Assert.Contains("What did not go in: \"Three rows.\": it does not fit any more", next.Said, StringComparison.Ordinal);
        Assert.Equal([(false, false), (true, true)], next.Changes.Select(static change => (change.IsGone, change.IsBack || change.IsGone)));
        _hasAi = true;
        Changes("rows = 5", "rows = 6", "Six rows.");
        next.Again(next.Changes[1]);
        await next.Work;
        next.Check();
        Assert.Equal(("rows = 6;\n", "one\nTWO\nthree\nfour\nfive\nsix\n"), (Source, Now(File3)));
        Assert.Equal([("Three rows.", false), ("A big two", false)], Desk(Started, Update).Changes.Select(static change => (change.Wish, change.IsGone)));
    }

    [Fact]
    public async Task Not_while_he_drives_and_not_when_the_tools_would_have_to_be_fetched()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion();
        (_drives, _tools.ToFetch) = (true, 300);
        var taken = _taken.Count;
        using var updated = Desk(commit: Update);
        Assert.Contains("Choose Make it again", updated.Said, StringComparison.Ordinal);
        await Pass(updated, 60);
        _drives = false;
        await Pass(updated, 60);
        Assert.Equal((WorkshopStep.Idle, 0), (updated.State.Step, Built));
        (_drives, _tools.ToFetch) = (true, 0);
        await Pass(updated, 60);
        Assert.Equal((WorkshopStep.Idle, 0), (updated.State.Step, Built));
        _drives = false;
        await Pass(updated);
        Assert.Equal(taken + 1, _taken.Count);
    }

    /// <summary>No internet, or he closes the app in the middle of it: with every start it is tried once more, three times for one version.</summary>
    [Fact]
    public async Task What_breaks_off_is_tried_again_at_the_next_start()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion();
        var taken = _taken.Count;
        _tools.Fault = "The source could not be fetched.";
        for (var start = 0; start < 2; start++)
        {
            using var updated = Desk(commit: Update);
            await Pass(updated, 90);
            Assert.Equal((WorkshopStep.Idle, "The source could not be fetched.", true), (updated.State.Step, updated.Said, updated.Changes.All(static change => change.IsGone)));
        }
        _tools.Fault = "";
        using var third = Desk(commit: Update);
        await Pass(third);
        Assert.Equal((taken + 1, "rows = 3;\n"), (_taken.Count, Source));
    }

    [Fact]
    public async Task After_three_starts_he_decides_himself()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion();
        _tools.Fault = "The source could not be fetched.";
        for (var start = 0; start < 3; start++) await Pass(Desk(commit: Update));
        _tools.Fault = "";
        using var fourth = Desk(commit: Update);
        Assert.Contains("Choose Make it again", fourth.Said, StringComparison.Ordinal);
        await Pass(fourth, 60);
        Assert.Equal((WorkshopStep.Idle, 0), (fourth.State.Step, Built));
        fourth.Again(fourth.Changes[1]);
        await fourth.Work;
        Assert.Equal((WorkshopStep.Ready, "rows = 3;\n", "one\ntwo\nthree\nfour\nfive\nsix\n"), (fourth.State.Step, Source, Now(File3)));
    }

    [Fact]
    public async Task When_he_stops_it_it_does_not_begin_again_by_itself()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion("rows = 5;\n");
        using var updated = Desk(commit: Update);
        _brain.Says(Call("ask", "\"question\":\"Five or six?\""));
        await Pass(updated);
        Assert.Equal((WorkshopStep.Asks, "Five or six?"), (updated.State.Step, updated.State.Text));
        updated.Stop();
        await Pass(Desk(commit: Update), 60);
        Assert.True(Desk(commit: Update).Changes.All(static change => change.IsGone));
        Assert.Equal("rows = 5;\n", await SourceForNext(Desk(commit: Update)));
    }

    /// <summary>He is asked in the middle of it. Afterwards it goes on with the next one.</summary>
    [Fact]
    public async Task After_a_question_it_goes_on_with_the_others()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion("rows = 5;\n");
        using var updated = Desk(commit: Update);
        _brain.Says(Call("ask", "\"question\":\"Five or six?\""));
        await Pass(updated);
        Changes("rows = 5", "rows = 6", "Six rows.");
        updated.Answer("Six");
        await updated.Work;
        Assert.Equal((WorkshopStep.Ready, "rows = 6;\n", "one\nTWO\nthree\nfour\nfive\nsix\n"), (updated.State.Step, Source, Now(File3)));
    }

    /// <summary>The program with them falls over here. The one that everybody has is back, and nobody tries the same again by itself.</summary>
    [Fact]
    public async Task When_the_program_with_them_does_not_start_he_is_told()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion();
        await Pass(Desk(commit: Update));
        var taken = _taken.Count;
        using var back = Desk(commit: Update);
        Assert.Equal("The program with your changes did not start here, so 1.4.0 is back as everybody has it.", back.Said);
        Assert.True(back.Changes.All(static change => change.IsBack));
        await Pass(back, 60);
        Assert.Equal(taken, _taken.Count);
    }

    /// <summary>The update came while an order was at work. His old changes go in by themselves, and the order is still offered to him afterwards.</summary>
    [Fact]
    public async Task An_order_that_the_update_has_cut_off_is_not_forgotten()
    {
        using var before = await ChangedTwiceAsync();
        _brain.Says(Call("ask", "\"question\":\"Really?\""));
        before.Order("Hide the clock", withReport: false);
        await before.Work;
        NewVersion();
        using var updated = Desk(commit: Update);
        Assert.All(["Nothing of it is in the program: \"Hide the clock\".", "goes in by itself now"], text => Assert.Contains(text, updated.Said, StringComparison.Ordinal));
        await Pass(updated);
        using var next = Desk(Started, Update);
        Assert.Equal(("Your 2 changes are in 1.4.0 now. The app was closed while your order was at work. Nothing of it is in the program: \"Hide the clock\".", "Hide the clock"), (next.Said, next.Unfinished));
        Changes("rows = 3", "rows = 4", "No clock.");
        next.Order(next.Unfinished, withReport: false);
        await next.Work;
        next.Check();
        Assert.Equal(("", "No clock."), (Desk(Started, Update).Unfinished, Desk(Started, Update).Changes[0].Words));
    }

    [Fact]
    public async Task What_does_not_pass_its_check_leaves_the_update_as_it_is()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion();
        _tools.Checks.Enqueue(new(false, "PROBLEM  Drawing"));
        var taken = _taken.Count;
        using var updated = Desk(commit: Update);
        await Pass(updated);
        Assert.Equal((taken, WorkshopStep.Idle), (_taken.Count, updated.State.Step));
        Assert.Contains("did not pass its own check", updated.Said, StringComparison.Ordinal);
        Assert.Equal(2, updated.Changes.Count(static change => change.IsGone));
    }

    /// <summary>He has allowed once that his music is started. The next version need not ask again, but for something new it does.</summary>
    [Fact]
    public async Task What_he_has_allowed_before_he_is_not_asked_again()
    {
        using var desk = Desk();
        Changes("rows = 2", "rows = 2; Process.Start(x)", "It starts your music.");
        desk.Order("Start my music", withReport: false);
        await desk.Work;
        desk.Take();
        await desk.Work;
        desk.Check();
        using var changed = Desk(number: Started);
        NewVersion();
        using var updated = Desk(commit: Update);
        var taken = _taken.Count;
        await Pass(updated);
        Assert.Equal(taken + 1, _taken.Count);

        using var again = Desk(Started, Update);
        NewVersion("rows = 5;\n");
        using var newest = Desk(commit: Commit);
        Changes("rows = 5", "rows = 5; Process.Start(x); Tell(\\\"https://example.com\\\")", "It starts your music.");
        await Pass(newest);
        Assert.Equal((WorkshopStep.Ready, "starts other programs, talks to the internet", taken + 1), (newest.State.Step, newest.State.Powers, _taken.Count));
    }

    /// <summary>An older program of his own that comes back has its changes. Nothing has to go anywhere.</summary>
    [Fact]
    public async Task Whoever_goes_back_to_his_own_program_has_everything_in_it()
    {
        using var before = await ChangedTwiceAsync();
        NewVersion();
        Desk(commit: Update).Dispose();
        using var back = Desk(number: 2);
        Assert.Equal("", back.Said);
        await Pass(back, 60);
        Assert.Equal((0, true), (Built, back.Changes.All(static change => change is { IsBack: false, IsGone: false })));
    }
}
