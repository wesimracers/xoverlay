using Wsr.Core.Backup;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The page Backup: two clicks to a daily backup, and on a new PC three clicks back.</summary>
public sealed class BackupPageTests
{
    private readonly StandInBackup _desk = new();
    private readonly StandInApp _app = new();

    public BackupPageTests()
    {
        _app.Settings.General.FirstRunDone = true;
        _app.Extras.Insert(0, _desk);
    }

    private Stage Open(int width = 1180, int height = 2400, float scale = 1) => new Stage(_app, [new HomePage(), new BackupPage(), new GeneralPage()], width, height, scale).Open("Backup");

    [Fact]
    public void The_folder_of_his_cloud_is_offered_and_one_click_is_enough()
    {
        _desk.View = _desk.View with { Clouds = [new CloudFolder("Google Drive", "G:\\My Drive")] };
        var stage = Open();
        Assert.Contains("Google Drive is on this PC", stage.Read(), StringComparison.Ordinal);
        stage.Click("Use it");
        Assert.Equal("choose Folder G:\\My Drive", _desk.Asked[^1]);
        stage.Folder = "D:\\Safe";
        stage.Click("Choose a folder");
        Assert.Equal("choose Folder D:\\Safe", _desk.Asked[^1]);
        // Whoever closes the window with the folders has chosen nothing.
        stage.Folder = null;
        stage.Click("Choose a folder");
        Assert.Equal(2, _desk.Asked.Count);
    }

    [Fact]
    public void What_was_found_can_be_chosen_and_the_code_can_be_kept()
    {
        _desk.View = StandInBackup.Rig();
        var stage = Open();
        Assert.Contains("yesterday 22:15", stage.Read(), StringComparison.Ordinal);
        stage.Click("Simucube Tuner").Click("iRacing: lap files").Click("When the PC shuts down").Click("Back up now");
        Assert.Equal(["without simucube", "with iracing/laps", "at the end False", "back up"], _desk.Asked);
        Assert.Contains("1 file, under 1 MB. It holds a sign-in and stays here, see below.", stage.Read(), StringComparison.Ordinal);
        Assert.Contains("3 of them hold a sign-in and stay here, see below.", stage.Read(), StringComparison.Ordinal);
        stage.Folder = "C:\\Mine";
        stage.File = "C:\\Mine\\a.cfg";
        stage.Click("Add a folder").Click("Add a file").Click("Keep them too, locked");
        Assert.Equal(["add C:\\Mine", "add file C:\\Mine\\a.cfg", "keys True"], _desk.Asked[^3..]);
        // As long as the code lies on this PC alone, he is asked to take it along.
        _desk.View = _desk.View with { WithKeys = true, HasLocked = true, Code = "7KQF2-9M2XA" };
        stage.Click("Copy the code").Click("Save the page with the code");
        Assert.Equal(("7KQF2-9M2XA", "sheet C:\\Mine"), (stage.Clipboard, _desk.Asked[^1]));
        Assert.True(stage.Shows("The page is saved"));
        stage.Click("I have written it down");
        Assert.Equal("keeps the code", _desk.Asked[^1]);
        _desk.View = _desk.View with { KeepsCode = true };
        _desk.SheetTrouble = "It could not be written there. Please take another folder.";
        stage.Click("Save it again");
        Assert.True(stage.Shows(_desk.SheetTrouble));
        Assert.False(stage.Shows("I have written it down"));
    }

    /// <summary>"Very simple for the user to back up and restore, even without a Google Drive account."</summary>
    [Fact]
    public void Two_files_are_saved_and_brought_back_with_one_click_each()
    {
        _desk.View = _desk.View with { Code = "7KQF2-9M2XA" };
        var stage = Open();
        stage.Folder = "E:\\Stick";
        stage.Click("Save a copy");
        Assert.Equal("save two E:\\Stick", _desk.Asked[^1]);
        Assert.True(stage.Shows("Both files are saved"));
        stage.Click("Show the files");
        Assert.Equal("/data/own", stage.Links[^1]);
        stage.Click("Copy the code");
        Assert.Equal("7KQF2-9M2XA", stage.Clipboard);
        _desk.SheetTrouble = "They could not be written there. Please take another folder.";
        stage.Click("Save a copy");
        Assert.True(stage.Shows(_desk.SheetTrouble));
        stage.Click("Bring them back");
        Assert.Equal("bring two E:\\Stick", _desk.Asked[^1]);
        Assert.False(stage.Shows(_desk.SheetTrouble));

        // The keys are from another PC: nothing has happened yet, and he can have the settings alone.
        _desk.View = _desk.View with { AsksCodeFor = "E:\\Stick\\wesimracers 2026-12-26" };
        Assert.False(stage.Send(default).Shows("Save a copy"));
        stage.Click("Only the settings");
        Assert.Equal("bring two E:\\Stick\\wesimracers 2026-12-26 without keys", _desk.Asked[^1]);
        _desk.View = _desk.View with { AsksCodeFor = "", After = ["Your settings are ready. 2 keys and sign-ins are back."], WantsStart = true };
        Assert.True(stage.Send(default).Shows("2 keys and sign-ins are back"));
        Assert.Single(stage.Read().Split("Start again now").Skip(1));
    }

    [Fact]
    public void A_file_of_keys_that_he_has_put_there_himself_asks_for_its_code()
    {
        _desk.View = _desk.View with { KeysWait = true };
        _desk.CodeThatFits = "7KQF2";
        var stage = Open();
        stage.Click("7KQF2-9M2XA-...").Type("WRONG").Click("Open it");
        Assert.True(stage.Shows("This code does not open it"));
        stage.Click("7KQF2-9M2XA-...").Type("7KQF2").Click("Open it");
        Assert.Equal("enter 7KQF2", _desk.Asked[^1]);
        Assert.False(stage.Shows("This code does not open it"));
        stage.Click("I sign in again myself");
        Assert.Equal("enter", _desk.Asked[^1]);
    }

    /// <summary>His words: "allow user to add and remove whatever is to sync. I would like now to delete several that I removed from the computer".</summary>
    [Fact]
    public void Every_program_can_be_taken_off_the_list_with_its_backups_and_put_back()
    {
        _desk.View = StandInBackup.Rig() with { To = BackupTo.GoogleDrive, SignedIn = true };
        var stage = Open();
        stage.ClickIcon("Remove Simucube Tuner");
        Assert.Contains("It goes into the folder \"quarantine\" of your Google Drive, and is deleted after 30 days.", stage.Read().ReplaceLineEndings(" "), StringComparison.Ordinal);
        Assert.Empty(_desk.Asked);
        stage.Click("Delete that too");
        Assert.Equal("take off simucube with its backups", _desk.Asked[^1]);
        stage.ClickIcon("Remove ButtKicker HaptiConnect").Click("Leave it").ClickIcon("Remove ButtKicker HaptiConnect").Click("Only off the list");
        Assert.Equal(["take off simucube with its backups", "take off buttkicker"], _desk.Asked);
        // Nothing is kept of this one, so there is nothing to ask.
        stage.ClickIcon("Remove Trading Paints");
        Assert.Equal("take off trading-paints", _desk.Asked[^1]);
        // Its sign-in lies in one package with those of all others, and it says so.
        _desk.View = _desk.View with { Rows = [StandInBackup.Rig().Rows[1] with { LoginsBefore = 1 }] };
        stage.Send(default).ClickIcon("Remove iRacing");
        Assert.Contains("Its sign-ins lie locked together with all others: new backups come without them, and the old ones go little by little.", stage.Read().ReplaceLineEndings(" "), StringComparison.Ordinal);
        stage.Click("Delete that too");
        Assert.True(stage.Shows("iRacing is off the list, and new backups come without it"));
        _desk.View = _desk.View with { Off = [new ProgramOff("noping", "NoPing"), new ProgramOff("x-mouse", "X-Mouse Button Control")] };
        stage.Click("X-Mouse Button Control");
        Assert.Equal("put back x-mouse", _desk.Asked[^1]);
    }

    /// <summary>What a backup says about places counts for nothing: he sees it, and decides.</summary>
    [Fact]
    public void A_folder_of_his_own_asks_where_it_shall_go()
    {
        var rig = StandInBackup.NewPc();
        var dash = new ReturnRow("dash", rig.Back[0].Versions, rig.Back[0].Versions[0]) { IsOwn = true, Plan = rig.Back[0].Plan, At = "E:/dash", Was = "E:\\dash", CanGoBack = true };
        _desk.View = rig with { Back = [dash] };
        var stage = Open();
        stage.Click("There again");
        Assert.Equal("put dash into E:\\dash", _desk.Asked[^1]);
        _desk.View = rig with { Back = [dash with { CanGoBack = false, Was = "//server/share" }] };
        stage = Open();
        Assert.False(stage.Shows("There again"));
        stage.Folder = "D:\\mine";
        stage.Click("Choose a folder");
        Assert.Equal("put dash into D:\\mine", _desk.Asked[^1]);
        _desk.View = rig with { Back = [dash with { Place = "D:\\mine" }] };
        Assert.True(Open().Shows("It goes to"));
    }

    [Fact]
    public void A_program_that_lost_its_files_asks_first()
    {
        _desk.View = StandInBackup.Rig() with { Rows = [StandInBackup.Rig().Rows[1] with { Shrunk = true, Files = 12, Size = 40_000 }] };
        var stage = Open();
        Assert.Contains("12 files now, 7184 before", stage.Read(), StringComparison.Ordinal);
        stage.Click("Yes, that is right");
        Assert.Equal(["agree iracing"], _desk.Asked);
        // As many files as before, but those with his logins are gone.
        _desk.View = _desk.View with { Rows = [_desk.View.Rows[0] with { FilesBefore = 12, Logins = 0, LoginsBefore = 4 }] };
        Assert.Contains("iRacing has much less than the last time: no file with a sign-in now, 4 before.", Open().Read(), StringComparison.Ordinal);
    }

    [Fact]
    public void On_a_new_pc_the_way_back_comes_first()
    {
        // He has chosen the place a moment ago: the page looks there by itself.
        _desk.View = StandInBackup.NewPc() with { Pcs = null, Back = [], From = "" };
        Open();
        Assert.Equal("find", Assert.Single(_desk.Asked.Distinct()));
        _desk.View = StandInBackup.NewPc();
        var stage = Open();
        Assert.True(stage.Find("Bring it back")!.Value.Y < stage.Find("What goes along")!.Value.Y);
        Assert.Contains("7175 new, 9 different.", stage.Read(), StringComparison.Ordinal);
        Assert.Contains("781 without a place on this PC: install the game first.", stage.Read(), StringComparison.Ordinal);
        Assert.Contains("Close OBS Studio first.", stage.Read(), StringComparison.Ordinal);
        stage.Click("Bring 5 programs back");
        Assert.Equal("bring back", _desk.Asked[^1]);
        stage.Click("Your code").Type("7kqf2 9m2xa").Click("Open them");
        Assert.Equal("open 7kqf2 9m2xa", _desk.Asked[^1]);
        // Another day of one program: first a look at what that would change.
        _desk.View = _desk.View with { Back = [.. _desk.View.Back.Select(static row => row.Name == "iRacing" ? row with { Plan = null } : row)] };
        stage.Click("Look what would change");
        Assert.Equal("compare", _desk.Asked[^1]);
    }

    [Fact]
    public void After_it_he_hears_what_to_look_at_and_can_take_it_back()
    {
        _desk.View = StandInBackup.Rig() with { Pcs = [new("RIG (Max)", DateTime.UtcNow)], From = "RIG (Max)", Brought = new BroughtBack(DateTime.UtcNow.AddDays(-30), ["iRacing", "OBS Studio"]), WantsStart = true, After = ["Look at your controls in iRacing."] };
        var stage = Open();
        Assert.True(stage.Shows("Look at your controls in iRacing."));
        // It says what that does before it does it.
        stage.Click("Take it back");
        Assert.Empty(_desk.Asked);
        Assert.Contains("iRacing and OBS Studio: everything becomes what it was", stage.Read(), StringComparison.Ordinal);
        stage.Click("Leave it").Click("Take it back").Click("Yes, take it back");
        Assert.Equal(["take back"], _desk.Asked);
        stage.Click("Start again now");
        Assert.Equal(Util.CommandKind.StartAgain, _app.Commands[^1].Kind);
        // What the start of the app has done nobody has seen.
        _desk.View = _desk.View with { WantsStart = false, Brought = new BroughtBack(DateTime.UtcNow, ["wesimracers"], "1 file of wesimracers did not come back.") };
        stage = Open();
        Assert.Contains("1 file of wesimracers did not come back.", stage.Read(), StringComparison.Ordinal);
        Assert.Contains("wait for your yes, each on its page.", stage.Read(), StringComparison.Ordinal);
    }

    [Fact]
    public void Google_takes_five_steps_and_a_version_with_a_client_one()
    {
        _desk.View = _desk.View with { To = BackupTo.GoogleDrive };
        var stage = Open();
        stage.File = "C:\\Downloads\\client.json";
        stage.Click("Choose the file");
        Assert.Equal("sign in C:\\Downloads\\client.json", _desk.Asked[^1]);
        stage.Click("Open", 2);
        Assert.Equal("https://console.cloud.google.com/auth/audience", stage.Links[^1]);
        _desk.View = _desk.View with { WantsClient = false };
        stage = Open();
        Assert.False(stage.Shows("1. Make a project"));
        stage.Click("Sign in");
        Assert.Equal("sign in", _desk.Asked[^1]);
        // Google shows an app only what the same client has made.
        stage.File = "D:\\my page.txt";
        stage.Click("Choose the file");
        Assert.Equal("sign in D:\\my page.txt", _desk.Asked[^1]);
        _desk.View = _desk.View with { Work = BackupWork.SigningIn, SignInLink = "https://accounts.google.com/x" };
        stage = Open().Click("Open the page again").Click("Cancel");
        Assert.Equal(("https://accounts.google.com/x", "stop"), (stage.Links[^1], _desk.Asked[^1]));
    }

    /// <summary>The PC is new and so is the app. Nobody who has a backup wants to answer its questions a second time.</summary>
    [Theory]
    [InlineData(1180, 820)]
    [InlineData(860, 560)]
    public void The_first_start_leads_there(int width, int height)
    {
        _app.Settings.General.FirstRunDone = false;
        var stage = new Stage(_app, [new FirstRunPage(), new HomePage(), new BackupPage()], width, height);
        Assert.Empty(stage.CutOff());
        stage.Click("I have a backup").Send(default);
        Assert.True(stage.Shows("Where shall it go?"));
        Assert.True(_app.Settings.General.FirstRunDone);
    }

    /// <summary>In every window, and in every state: nothing is cut off, and the page comes to rest.</summary>
    [Theory]
    [InlineData(1180, 1f)]
    [InlineData(860, 1f)]
    [InlineData(860, 1.5f)]
    public void Everything_fits(int width, float scale)
    {
        foreach (var view in (BackupView[])[new() { HasLooked = true, WantsClient = true }, StandInBackup.Rig(), StandInBackup.Rig() with { WithKeys = true, Code = "7KQF2-9M2XA-0C4TD-RW8HE-5BNJ3", Work = BackupWork.Saving, Doing = "Assetto Corsa Competizione" }, StandInBackup.NewPc(), StandInBackup.Rig() with { To = BackupTo.GoogleDrive }])
        {
            _desk.View = view;
            var stage = Open(width, scale: scale);
            Assert.Empty(stage.CutOff());
            Assert.InRange(stage.Send(default).Passes, 1, 1);
        }
    }
}
