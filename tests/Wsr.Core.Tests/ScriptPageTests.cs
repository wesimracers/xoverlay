using Wsr.Core.Buttons;
using Wsr.Core.Scripts;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The page Scripts: his list, one of them, and the links.</summary>
public sealed class ScriptPageTests
{
    private readonly StandInScripts _desk = StandInScripts.Rig();
    private readonly StandInApp _app = new();

    public ScriptPageTests()
    {
        _app.Settings.General.FirstRunDone = true;
        _app.Extras.Insert(0, _desk);
    }

    private Stage Open(int width = 1180, int height = 1800, float scale = 1) => new Stage(_app, [new HomePage(), new ScriptsPage(), new ButtonsPage()], width, height, scale).Open("Scripts");

    [Fact]
    public void All_scripts_of_a_folder_come_in_with_one_click()
    {
        var stage = Open();
        stage.Folder = @"E:\scripts";
        stage.Click("Add all scripts of a folder");
        Assert.Contains(@"add folder E:\scripts", _desk.Asked);
        Assert.True(stage.Shows("26 scripts added. They run when you say so"), stage.Read());
        _desk.Trouble = "There is no script in this folder.";
        stage.Click("Add all scripts of a folder");
        Assert.True(stage.Shows("There is no script in this folder."));
    }

    [Fact]
    public void He_adds_one_and_says_when_it_runs()
    {
        _desk.All.Clear();
        var stage = Open();
        Assert.Contains("no AI can add or start one", stage.Read().Replace('\n', ' '), StringComparison.Ordinal);
        stage.File = @"C:\Mine\clean-up.ps1";
        stage.Click("Add a script or a program");
        Assert.Equal(@"add C:\Mine\clean-up.ps1", _desk.Asked[^1]);
        // It is open at once.
        stage.Click("Only when I say so", 1).Click("Once a day");
        Assert.StartsWith("change", _desk.Asked[^1], StringComparison.Ordinal);
        Assert.Contains(", OnceADay, ", _desk.Asked[^1], StringComparison.Ordinal);
        _desk.All.Clear();
        _desk.All.Add(new ScriptRow(new ScriptEntry { Id = "vrs", Name = "Setups of the week", File = @"E:\tools\fetch.ps1", When = ScriptWhen.OnceAWeek }, new ScriptState()) { IsAllowed = true, IsThere = true, Next = DateOnly.FromDateTime(DateTime.Now).AddDays(1) });
        stage.Send(default);
        Assert.True(stage.Shows("Once a week. Next: tomorrow"), stage.Read());
        stage.Click("Setups of the week").Click("Monday").Click("Thursday");
        Assert.StartsWith("change Setups of the week, OnceAWeek", _desk.Asked[^1], StringComparison.Ordinal);
        _desk.Trouble = "This is no script and no program that Windows can start.";
        stage.Click("Add a script or a program");
        Assert.True(stage.Shows(_desk.Trouble));
    }

    [Fact]
    public void One_that_he_has_not_seen_waits_for_him()
    {
        var stage = Open().Click("Router first");
        Assert.Contains("Its file or one beside it has changed, or it came with your backup.", stage.Read(), StringComparison.Ordinal);
        stage.Click("Look at it").Click("Let it run");
        Assert.Equal(Path.Combine("scripts", "router.cmd"), stage.Links[^1]);
        Assert.Equal("allow router", _desk.Asked[^1]);
        stage.Click("Take it off the list");
        Assert.Equal("remove router", _desk.Asked[^1]);
    }

    [Fact]
    public void Every_script_can_be_paused_beside_its_bin()
    {
        var stage = Open();
        stage.ClickIcon("Pause Lights of the rig");
        Assert.Equal("pause lights", _desk.Asked[^1]);
        Assert.Contains("Paused, it does not start.", stage.Read(), StringComparison.Ordinal);
        stage.ClickIcon("Let Lights of the rig go on");
        Assert.Equal("go on lights", _desk.Asked[^1]);
    }

    /// <summary>His words: "allowing user to delete one by one or add".</summary>
    [Fact]
    public void Every_script_has_a_bin_and_one_click_brings_it_back()
    {
        var stage = Open();
        stage.ClickIcon("Remove Lights of the rig");
        Assert.Equal("remove lights", _desk.Asked[^1]);
        // It is not opened by that.
        Assert.False(stage.Shows("What it said last"));
        stage.Click("Undo");
        Assert.Equal("put back", _desk.Asked[^1]);
    }

    [Fact]
    public void What_went_wrong_and_what_it_said_can_be_read()
    {
        var stage = Open();
        Assert.Contains("it ended with 1", stage.Read(), StringComparison.Ordinal);
        stage.Click("Lights of the rig");
        Assert.True(stage.Shows("ConnectionError: no answer from 192.168.1.40"));
    }

    [Fact]
    public void A_link_that_leads_to_nowhere_is_repaired_with_one_click()
    {
        var stage = Open();
        Assert.Contains("that folder is gone. What is written there gets lost.", stage.Read(), StringComparison.Ordinal);
        stage.Click("Make the folder").ClickIcon("Remove documents/iRacing/telemetry");
        Assert.Equal(["make {documents}/iRacing/telemetry", "forget {documents}/iRacing/telemetry"], _desk.Asked[^2..]);
        // One in good order can go as well, and come back.
        stage.ClickIcon("Remove documents/iRacing/paint").Click("Undo");
        Assert.Equal(["forget {documents}/iRacing/paint", "put back {documents}/iRacing/paint"], _desk.Asked[^2..]);
        stage.Folder = Path.Combine(Path.GetTempPath(), "replay");
        stage.Click("Make a new link");
        Assert.Equal($"link {Path.Combine(stage.Folder, "replay")} to {stage.Folder}", _desk.Asked[^1]);
    }

    /// <summary>On a button of the wheel, as everything else the app can do.</summary>
    [Fact]
    public void Every_script_can_lie_on_a_button()
    {
        var jobs = ButtonWords.Jobs([], [], _desk.All.Select(static row => (row.Entry.Id, row.Entry.Name)));
        Assert.Contains(jobs, static job => job is { Group: "Scripts", Title: "Run Lights of the rig" } && job.Command == new AppCommand(CommandKind.RunScript, "lights"));
        Assert.Equal(new AppCommand(CommandKind.RunScript, "lights"), AppCommand.Parse(new AppCommand(CommandKind.RunScript, "lights").ToString()));
    }

    [Theory]
    [InlineData(1180, 1f)]
    [InlineData(860, 1f)]
    [InlineData(860, 1.5f)]
    public void Everything_fits(int width, float scale)
    {
        foreach (var open in (string[])["", "Old paints and replays", "Router first", "Voicemeeter"])
        {
            var stage = Open(width, scale: scale);
            if (open.Length > 0) stage.Click(open);
            Assert.Empty(stage.CutOff());
            Assert.InRange(stage.Send(default).Passes, 1, 1);
        }
    }
}
