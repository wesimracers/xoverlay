using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Wsr.Core.Buttons;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>What somebody meets who has never seen this app: the first questions, the first look at Home, and the texts he reads before.</summary>
public sealed partial class NewcomerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-newcomer").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Stage Open(string page, Action<StandInApp>? prepare = null, int width = 1180, int height = 820)
    {
        var app = new StandInApp();
        app.Settings.General.FirstRunDone = true;
        WholeApp.Furnish(app, Directory.CreateDirectory(Path.Combine(_folder, "data")).FullName);
        prepare?.Invoke(app);
        app.Save();
        return new Stage(app, WholeApp.Pages(), width, height).Open(page);
    }

    [Fact]
    public void Overlays_can_be_arranged_before_any_game_has_ever_run()
    {
        var context = new OverlayContext(new RaceState(NoKnowledge.Instance)) { Example = true };
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        foreach (var overlay in AllOverlays.Create())
        {
            var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings(), context.Race.Info, fonts, 16);
            var (width, height) = overlay.Measure(context, style);
            var list = new DisplayList();
            list.Begin(Math.Max(8, width), Math.Max(4, height), style.Background);
            overlay.Compose(context, style, list);
        }
    }

    [Fact]
    public void Whoever_moves_the_overlays_from_Home_reads_how_and_in_which_game()
    {
        Assert.Contains("Drag every overlay to where you want it in iRacing. Pull an edge or a corner to change its size", Moving("Home", "iRacing", any: true), StringComparison.Ordinal);
        Assert.Contains("Drag every overlay to where you want it. Pull an edge or a corner to change its size", Moving("Overlays", "", any: true), StringComparison.Ordinal);
        Assert.Contains("All overlays are off. Switch on first what you want to see.", Moving("Home", "iRacing", any: false), StringComparison.Ordinal);
        Assert.Contains("All overlays are off. Switch on first what you want to see.", Moving("Overlays", "", any: false), StringComparison.Ordinal);

        string Moving(string page, string game, bool any) => Open(page, app =>
        {
            app.Status = new AppStatus { Arranging = true, ArrangedFor = game, Problem = "The disk is full." };
            app.Settings.EditOverlay(app.Overlays[0].Spec).On = any;
        }).Read().Replace('\n', ' ');
    }

    /// <summary>Nothing happened, and nobody said why.</summary>
    [Fact]
    public void Whoever_wants_to_move_overlays_while_the_car_drives_is_told_to_stop()
    {
        var stage = Open("Home", app => app.Status = new AppStatus { Connected = true, Moving = true }).Click("Move overlays on screen");
        Assert.True(stage.Shows("Stop the car first. Overlays cannot be moved while you drive"));
        Assert.Empty(stage.App.Commands);
    }

    [Fact]
    public void In_a_small_window_the_name_of_the_second_game_is_whole()
    {
        var stage = Open("Overlays", app => Assert.True(app.Settings.Meet(Sim.IRacing) && app.Settings.Meet(Sim.LeMansUltimate)), 860, 560).Click("Places in iRacing");
        Assert.True(stage.Shows("Places in Le Mans Ultimate"));
        Assert.Empty(stage.CutOff());
    }

    /// <summary>How Americans spell it, words of other programs, and of things that are no setting.</summary>
    [Theory]
    [InlineData("color")]
    [InlineData("tire")]
    [InlineData("colorblind")]
    [InlineData("trans")]
    [InlineData("transparency")]
    [InlineData("bigger")]
    [InlineData("fps")]
    [InlineData("mph")]
    [InlineData("redline")]
    [InlineData("autostart")]
    [InlineData("api key")]
    [InlineData("layout")]
    [InlineData("import")]
    [InlineData("version")]
    [InlineData("columns")]
    [InlineData("cpu")]
    [InlineData("reserve")]
    [InlineData("push to talk")]
    [InlineData("blacklist")]
    [InlineData("uninstall")]
    [InlineData("hotkeys")]
    [InlineData("bug report")]
    [InlineData("do not disturb")]
    [InlineData("miles")]
    [InlineData("metric")]
    [InlineData("kilometers")]
    [InlineData("background")]
    [InlineData("theme")]
    [InlineData("radar")]
    [InlineData("tire wear")]
    [InlineData("safety rating")]
    [InlineData("tray")]
    [InlineData("quit")]
    [InlineData("login")]
    [InlineData("mute")]
    [InlineData("qr")]
    [InlineData("reminder")]
    [InlineData("rotary encoder")]
    [InlineData("export")]
    [InlineData("position in le mans ultimate")]
    public void The_search_knows_the_words_people_use(string word) => Assert.False(Open("Home").Click("Find a setting").Type(word).Shows("Nothing found."));

    /// <summary>What is no setting has no switch among the results: they lead to where it is.</summary>
    [Fact]
    public void The_search_leads_to_a_page()
    {
        var stage = Open("Home").Click("Find a setting").Type("uninstall");
        Assert.True(stage.Shows("On the page Help and updates."));
        Assert.False(stage.Click("Open").Shows("Results"));
        Assert.True(stage.Shows("Ready to race?"));
    }

    /// <summary>"Press confirm", says the engineer, and he looks for it.</summary>
    [Fact]
    public void The_search_finds_a_job_that_no_button_has_yet()
    {
        var stage = Open("Home", app => app.Settings.Buttons.Always.Clear()).Click("Find a setting").Type("confirm");
        stage.Click("Choose a button");
        Assert.True(stage.Shows("New button"));
        Assert.Equal(ListenFor.Input, stage.App.Service<IButtonDesk>().Now.Listening);
        Assert.False(stage.Key(UiKey.A, ctrl: true).Type("show").Shows("Jobs without a button"));
    }

    [Fact]
    public void What_the_app_costs_is_told_beside_a_game()
    {
        Assert.False(Open("Home", app => app.Status = new AppStatus { CpuPercent = 9.8f }).Shows("This app uses"));
        Assert.True(Open("Home", app => app.Status = new AppStatus { Connected = true, CpuPercent = 0.2f }).Shows("This app uses 0.2 % of the processor"));
    }

    [Theory]
    [InlineData("Next")]
    [InlineData("Skip the rest")]
    public void The_offer_to_undo_the_import_ends_with_its_page(string way)
    {
        File.WriteAllText(Path.Combine(_folder, "overlay.json"), """{"fuel_settings":{"reserve_liters":2}}""");
        var app = new StandInApp { Folders = [_folder] };
        WholeApp.Furnish(app, _folder);
        var stage = new Stage(app, WholeApp.Pages()).Click("Bring them along");
        Assert.True(stage.Shows("Taken over"));
        Assert.False(stage.Click(way).Shows("Taken over"));
        Assert.Equal(2, app.Settings.Race.FuelReserve);
    }

    [Fact]
    public void Own_rules_do_not_promise_a_voice_that_is_switched_off()
    {
        Assert.True(Open("Before the race").Shows("you hear it, at most twice in a race."));
        Assert.True(Open("Before the race", app => app.Settings.Engineer.On = false).Shows("The engineer would remind you of them, but he is switched off."));
    }

    [Fact]
    public void A_button_for_talking_says_when_nobody_could_hear()
    {
        Assert.True(Look(app => app.Crew = new Crew("Windows voice", "", "", "", "")).Shows("He cannot hear you yet."));
        Assert.True(Look(app => app.Settings.Engineer.On = false).Shows("The engineer is off."));
        Assert.False(Look(app => app.Crew = new Crew("Windows voice", "Gemini", "", "", "")).Shows("He cannot hear you yet."));

        Stage Look(Action<StandInApp> prepare) => Open("Buttons", prepare).ScrollTo("Talk to the engineer", 600, 480);
    }

    [Fact]
    public void Whoever_has_given_the_first_job_is_not_asked_for_it_again()
    {
        var stage = Open("Buttons", app => (app.Settings.Buttons.Profiles[0].Mappings, app.Settings.Buttons.Always) = ([], []));
        Assert.True(stage.Shows("Nothing here yet. Choose what you want first, then press the button for it."));
        stage.App.Settings.Buttons.Always.Add(new Mapping { Input = "Key:F13", Action = new ButtonAction { Kind = ActionKind.App, Command = "talk" } });
        stage.Send(default);
        Assert.True(stage.Shows("Choose what you want next, then press the button for it.") && stage.Shows("Press a key in the game"));
        Assert.False(stage.Shows("Nothing here yet. Choose what you want first, then press the button for it."));
    }

    [Fact]
    public void A_job_counts_as_soon_as_a_button_does_it()
    {
        var settings = new ButtonSettings();
        Assert.True(settings.Has(CommandKind.Talk, CommandKind.SendReply));
        Assert.False(settings.Has(CommandKind.Talk));
        var line = new Mapping { Action = new ButtonAction { Kind = ActionKind.App, Command = "talk" } };
        settings.Profiles[0].Mappings.Add(line);
        Assert.False(settings.Has(CommandKind.Talk));
        line.Input = "Key:F13";
        Assert.True(settings.Has(CommandKind.Talk));
        settings.On = false;
        Assert.False(settings.Has(CommandKind.Talk));
        settings.Always.Add(line);
        Assert.True(settings.Has(CommandKind.Talk));
        line.On = false;
        Assert.False(settings.Has(CommandKind.Talk));
    }

    // ---- README and guide ----

    /// <summary>Names of Windows, of a game or of a web page, what stands on the phone at the door, and a tab that has its name from an enum.</summary>
    // private static readonly string[] NotOurs = ["Shops", "Windows protected your PC", "More info", "Run anyway", "Smart App Control", "Settings, Gameplay, Enable Plugins", "Enable Plugins", "Downloads", "Properties", "Unblock", "Racing, free at about 21:48", "Short break in 9 min"];  // 261226-110601 CLA
    private static readonly string[] NotOurs = ["Shops", "Windows protected your PC", "More info", "Run anyway", "Smart App Control", "Settings, Gameplay, Enable Plugins", "Enable Plugins", "Downloads", "Videos", "Media Feature Pack", "Properties", "Unblock", "Racing, free at about 21:48", "Short break in 9 min"];  // 261226-110601 CLA

    [GeneratedRegex(@"```.*?```|\*\*", RegexOptions.Singleline)]
    private static partial Regex NoName();

    [GeneratedRegex(@"\*([^*\n]+)\*")]
    private static partial Regex Quoted();

    /// <summary>A reader looks for the word that he has read. When a button gets another name, the texts have to follow.</summary>
    [Theory]
    [InlineData("README.md")]
    [InlineData("docs/GUIDE.md")]
    [InlineData("docs/PRIVACY.md")]
    [InlineData("docs/SHOPS.md")]
    public void Every_name_that_a_text_quotes_is_in_the_program(string text)
    {
        var root = Root();
        var code = string.Concat(Directory.EnumerateFiles(Path.Combine(root, "src", "Wsr.Core"), "*.cs", SearchOption.AllDirectories).Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)).Select(File.ReadAllText));
        var names = Quoted().Matches(NoName().Replace(File.ReadAllText(Path.Combine(root, text)), "\0")).Select(match => match.Groups[1].Value).Distinct().Except(NotOurs).ToList();
        var gone = names.FindAll(name => !code.Contains($"\"{name}\"", StringComparison.Ordinal));
        Assert.True(names.Count > 0 && gone.Count == 0, $"Not in the program: {string.Join(", ", gone)}");
    }

    private static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
}
