using Wsr.Core.Doctor;
using Wsr.Core.Drawing;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Update;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The page "Help and updates" and the first question, used like a person uses them.</summary>
public sealed class UpdatePageTests
{
    private static readonly UpdateState Found = new(UpdateStep.Found, "Version 1.4.0 is out.", new UpdateNews(new Version(1, 4, 0), default, default, new Version(10, 0), "", 1, "", ["Fixed: fuel after a stop under yellow."]));

    private static (Stage Stage, StandInDesk Desk) Open(Action<StandInDesk>? prepare = null, int height = 1400)
    {
        var (app, desk) = (new StandInApp(), new StandInDesk());
        app.Settings.General.FirstRunDone = true;
        app.Extras.Insert(0, desk);
        prepare?.Invoke(desk);
        return (new Stage(app, [new InstallPage(), new HomePage(), new UpdatesPage()], height: height).Open(UpdatesPage.Name), desk);
    }

    [Theory]
    [InlineData(1180, 820, 1)]
    [InlineData(860, 560, 1.5f)]
    [InlineData(2000, 1200, 2)]
    public void Nothing_is_cut_off_and_the_page_comes_to_rest(int width, int height, float scale)
    {
        foreach (var asks in new[] { false, true })
            foreach (var home in Enum.GetValues<ProgramHome>())
            {
                var (app, desk) = (new StandInApp(), new StandInDesk { AsksWhereToLive = asks, Home = home, Update = Found, Previous = "1.3.3", InstalledVersion = "1.3.2", ProgramFolder = @"D:\Some folder with a long name\and one more\Downloads" });
                desk.CheckUp = new CheckUp([Checks.Drive("D:", 5)!, Checks.Power(new(true, false))!, Checks.Controllers(["Left box", "Wheel"], true)!]);
                app.Extras.Insert(0, desk);
                var stage = new Stage(app, [new InstallPage(), new UpdatesPage()], width, height, scale).Open(UpdatesPage.Name);
                for (var turn = 0; turn < 8; turn++)
                {
                    Assert.Empty(stage.CutOff());
                    Assert.Equal(1, stage.Send(default).Passes);
                    stage.Move((int)(width * scale / 2), (int)(height * scale / 2)).Send(new(UiEventKind.Wheel, (int)(width * scale / 2), (int)(height * scale / 2), Wheel: -360));
                }
            }
    }

    [Fact]
    public void A_new_version_is_installed_only_by_the_driver_and_never_while_a_game_runs()
    {
        var (stage, desk) = Open(desk => (desk.Update, desk.GameRuns) = (Found, true));
        Assert.True(stage.Shows("Fixed: fuel after a stop under yellow."));
        stage.Click("After the race");
        Assert.Empty(desk.Asked);
        desk.GameRuns = false;
        stage.Send(default).Click("Install 1.4.0 and start again");
        Assert.Equal(["update"], desk.Asked);
    }

    [Fact]
    public void The_way_back_exists_only_when_there_is_a_version_before()
    {
        Assert.False(Open().Stage.Shows("If this version gives you trouble"));
        var (stage, desk) = Open(desk => desk.Previous = "1.3.3");
        stage.Click("If this version gives you trouble").Click("Go to 1.3.3 and start again");
        Assert.Equal(["back"], desk.Asked);
    }

    [Fact]
    public void A_build_without_a_key_says_so_instead_of_pretending_to_look()
    {
        var (stage, _) = Open(desk => desk.CanUpdate = false);
        Assert.True(stage.Shows("This build cannot look for updates."));
        Assert.False(stage.Shows("Look now"));
    }

    [Fact]
    public void A_finding_leads_to_the_place_where_it_is_put_right()
    {
        var (stage, _) = Open(desk => desk.CheckUp = new CheckUp([Checks.Power(new(false, true))!]));
        stage.Click("Show");
        Assert.Equal(["ms-settings:powersleep"], stage.Links);
        (stage, _) = Open(desk => desk.CheckUp = new CheckUp([new Finding(true, "Something", "Look there.", "Home")]));
        // Home says the same in its headline.
        Assert.True(stage.Click("Show").Shows("Before you race") && stage.Shows("Something. Look there."));
    }

    [Fact]
    public void Nobody_says_that_all_is_well_before_somebody_has_looked()
    {
        Assert.True(Open().Stage.Shows("All is well"));
        var (stage, _) = Open(desk => desk.CheckUp = null);
        Assert.True(stage.Shows("are looked at while you do not drive.") && !stage.Shows("All is well"), stage.Read());
        Assert.True(stage.Open("Home").Shows("Ready when you are"));
    }

    [Fact]
    public void The_report_can_only_be_copied_where_it_can_be_read()
    {
        var (stage, desk) = Open(desk => desk.Report = "wesimracers 1.3.4, installed\nWindows 10.0.26100");
        Assert.False(stage.Shows("Copy it"));
        stage.Click("Read the report");
        Assert.True(stage.Shows("Windows 10.0.26100"));
        // An error that comes in this very moment is not in what he has read, so it is not in what he copies.
        var read = desk.Report;
        desk.Report += "\nsomething new";
        stage.Click("Copy it");
        Assert.Equal((read, 0), (stage.Clipboard, stage.Links.Count));
        stage.Click("Copy it and write to us on GitHub");
        // Assert.StartsWith("https://github.com/wesimracers/xoverlay/issues/new?", Assert.Single(stage.Links));  // 261226-224151 CLA
        Assert.StartsWith("https://github.com/wesimracers/overlay/issues/new?", Assert.Single(stage.Links));  // 261226-224151 CLA
        Assert.Contains("forget", desk.Asked);
    }

    [Fact]
    public void Whoever_does_not_want_to_tell_about_a_crash_can_forget_it()
    {
        var (stage, desk) = Open(desk => desk.Crashed = true);
        stage.Click("Read the report").Click("Forget it");
        Assert.Equal(["forget"], desk.Asked);
        Assert.Equal("", stage.Clipboard);
    }

    [Theory]
    [InlineData(860, 560)]
    [InlineData(1180, 820)]
    public void The_way_on_lies_on_top_of_nothing(int width, int height)
    {
        var app = new StandInApp();
        app.Extras.Insert(0, new StandInDesk { AsksWhereToLive = true });
        var stage = new Stage(app, [new InstallPage(), new UpdatesPage()], width, height);
        var texts = stage.List.Commands.ToArray().Where(static command => command.Kind == DrawKind.Text).Select(static command => command.Box).ToList();
        var lowest = stage.List.Commands.ToArray().Where(static command => command.Kind is DrawKind.Fill or DrawKind.Stroke && command.Box.Width > 700 && command.Box.Height < 300).Max(static command => command.Box.Bottom);
        Assert.True(lowest <= height - 64, $"{lowest} of {height}");
        Assert.True(texts.Count > 8);
    }

    /// <summary>Only an app that runs can make the backup when the PC goes off, so an installed one starts with Windows. The choice stands beside the first question, and in it nothing is hidden.</summary>
    [Fact]
    public void An_installed_one_starts_with_Windows_unless_he_says_no()
    {
        var (stage, desk) = Open(desk => (desk.AsksWhereToLive, desk.StartsWithWindows) = (true, false));
        Assert.True(stage.Shows("Start with Windows"));
        stage.Click("Start with Windows").Click("Next");
        Assert.Equal(["install, but no start with Windows"], desk.Asked);
        // Who only runs it gets nothing into his Windows, and no question about it.
        stage.Click("Only run it");
        Assert.False(stage.Shows("Start with Windows"));

        // Whoever had the program before this was so hears of it once.
        (stage, desk) = Open(desk => (desk.TellsOfStart, desk.StartsWithWindows) = (true, true));
        stage.Open("Home");
        Assert.True(stage.Shows("wesimracers starts with Windows now") && stage.Shows("makes your backup when the PC shuts down"), stage.Read());
        stage.Click("No, I start it myself");
        Assert.Equal((false, false), (desk.TellsOfStart, desk.StartsWithWindows));
        Assert.False(stage.Shows("wesimracers starts with Windows now"));
    }

    [Theory]
    [InlineData("Install", "install")]
    [InlineData("Only run it", "stay")]
    public void The_first_question_covers_everything_until_it_is_answered(string answer, string expected)
    {
        var (stage, desk) = Open(desk => desk.AsksWhereToLive = true, 820);
        Assert.False(stage.Shows("Help and updates"));
        stage.Click(answer).Click("Next");
        Assert.Equal([expected], desk.Asked);
        desk.AsksWhereToLive = false;
        Assert.True(stage.Send(default).Shows("Help and updates"));
    }

    // ---- sharing with other Windows users ----

    /// <summary>Everybody with an account on this PC can let him in, and a button in those settings can start a program.</summary>
    [Fact]
    public void Whoever_was_let_in_by_somebody_uses_those_settings_only_when_he_says_so()
    {
        foreach (var (answer, goesOn) in new[] { ("", "Next"), ("", "Skip the rest"), ("Shared", "Next"), ("Shared", "Skip the rest") })
        {
            var app = new StandInApp { OtherUsers = [new("1", "Maria"), new("2", "Tom")], SharedBy = [new("1", "Maria")] };
            var stage = new Stage(app, [new FirstRunPage(), new GeneralPage()]);
            Assert.True(stage.Shows("You can use those of Maria, with everything the app has learned. A button can start a program, so only with somebody you trust."));
            if (answer.Length > 0) stage.Click(answer);
            stage.Click(goesOn);
            // Maria has not let Tom in, and that is not for this user to change.
            Assert.Equal(answer.Length > 0 ? new[] { "1" } : [], app.Now.With);
        }
    }

    [Fact]
    public void The_code_for_shared_keys_is_typed_in_where_the_other_one_finds_it()
    {
        var app = new StandInApp { OtherUsers = [new("1", "Maria")], WantsCode = true, WaitsForStart = true };
        app.Settings.General.FirstRunDone = true;
        app.Change(new Sharing(["1"], false));
        var stage = new Stage(app, [new GeneralPage()], height: 1400);
        Assert.False(stage.Shows("Share your keys too"));
        stage.Click("Code for the shared keys").Key(UiKey.Tab);
        var box = stage.Find("Code for the shared keys")!.Value;
        stage.Click(stage.Width - 200, box.Y + 14).Type("wrong").Key(UiKey.Enter);
        Assert.True(stage.Shows("This code does not fit."));
        stage.Click(stage.Width - 200, box.Y + 14).Type("ABCDE-FGHJK").Key(UiKey.Enter);
        Assert.True(stage.Shows("Done. You use the same keys now."));
        stage.Click("Start again now");
        Assert.Equal(CommandKind.StartAgain, Assert.Single(app.Commands).Kind);

        (app.WantsCode, app.Code) = (false, "7KQF2-9M2XA");
        Assert.False(stage.Send(default).Shows("7KQF2-9M2XA"));
        Assert.True(stage.Click("The code for the others").Shows("7KQF2-9M2XA"));
    }

    /// <summary>The licence of the font asks for it.</summary>
    [Fact]
    public void The_licences_of_the_font_and_of_NET_can_be_read_in_the_app()
    {
        var stage = new Stage(new StandInApp(), [new GeneralPage()], height: 5000).Click("More").Click("Licences of others");
        Assert.True(stage.Shows("SIL OPEN FONT LICENSE Version 1.1"));
        Assert.True(stage.Shows("Copyright (c) .NET Foundation and Contributors"));
    }

    [Fact]
    public void Starting_with_Windows_is_asked_of_Windows_and_not_offered_where_it_cannot_work()
    {
        var (app, desk) = (new StandInApp(), new StandInDesk());
        app.Extras.Insert(0, desk);
        var stage = new Stage(app, [new GeneralPage()]).Click("Start with Windows");
        Assert.True(desk.StartsWithWindows);
        stage.Click("Start with Windows");
        Assert.False(desk.StartsWithWindows);
        desk.StartsWithWindows = null;
        Assert.False(stage.Send(default).Shows("Start with Windows"));
    }

    [Fact]
    public void Removing_and_the_data_folder_are_one_press_away()
    {
        var (stage, desk) = Open();
        stage.Click("Open the data folder").Click("Remove from this PC");
        Assert.Equal([@"C:\data"], stage.Links);
        Assert.Equal(["remove"], desk.Asked);
        Assert.False(Open(desk => desk.Home = ProgramHome.Portable).Stage.Shows("Remove from this PC"));
    }
}
