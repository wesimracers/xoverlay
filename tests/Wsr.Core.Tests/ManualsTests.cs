using Wsr.Core.Manuals;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Setup.Cars;
using Wsr.Tests;
using static Wsr.Core.Tests.ManualsPdfMaker;

namespace Wsr.Core.Tests;

public sealed class ManualsTests : WithFolder
{
    private const string Page = "https://www.iracing.com/resources/user-manuals/", Files = "https://s100.iracing.com/wp-content/uploads/";
    private const string Ferrari = Files + "2024/06/Ferrari-296-GT3-V4.pdf", NewFerrari = Files + "2027/03/Ferrari-296-GT3-V5.pdf";
    private static readonly CarLibrary Cars = new();
    private static readonly PlayerCarInfo InFerrari = new() { Path = "ferrari296gt3", Name = "Ferrari 296 GT3" };
    private readonly FakeWeb _web = new();
    private DateTime _now = new(2027, 1, 4, 20, 0, 0, DateTimeKind.Utc);
    private bool _drives;

    private ManualShelf Shelf() => new(_folder, Cars, _web, () => !_drives, (pdf, text) => Task.FromResult((PdfOutcome)PdfText.Run(pdf, text)), () => _now);

    private static async Task Look(ManualShelf shelf, PlayerCarInfo car, Sim sim = Sim.IRacing)
    {
        shelf.Drives(sim, car.Path, car.Name);
        await shelf.Work;
    }

    private static string Link(string address, string caption) =>
        $"<figure class=\"x\"><a href=\"{address}\" target=\"_blank\"><img src=\"cover.jpg\"/></a><figcaption class=\"y\">{caption}</figcaption></figure>\n";

    private static byte[] Manual(string bar) => new ManualsPdfMaker().Pages(
        Line(36, 760, "FERRARI 296 GT3 | USER MANUAL") + Line(36, 740, "REAR", 14)
        + Lines(36, 700, "ANTI-ROLL BAR", $"The bar can be set from {bar}, and a higher number is stiffer.", "This line is only here so that the page has enough letters.")).Done();

    private static WebAnswer Pdf(byte[] content, string mark) => new(200, [new WebHeader("etag", mark)], new MemoryStream(content));

    // ---- finding and loading ----

    /// <summary>"Did you add all the car manuals from iRacing?": they come for every car that he has setups of, one with each call.</summary>
    [Fact]
    public async Task The_manuals_of_all_his_cars_come_one_after_the_other()
    {
        const string bmw = Files + "2024/07/BMW-M4-GT3-Manual_V3.pdf";
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3") + Link(bmw, "BMW M4 GT3 EVO")).On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\"")).On(bmw, _ => Pdf(Manual("1 to 7"), "\"b\""));
        var shelf = Shelf();
        string[] folders = ["somebody else's car", "ferrari296gt3", "bmwm4gt3"];
        for (var i = 1; i <= 2; i++)
        {
            shelf.LookFor(folders);
            await shelf.Work;
            Assert.Equal(i, shelf.All.Count);
        }
        var calls = _web.Calls.Count;
        shelf.LookFor(folders);
        await shelf.Work;
        Assert.Equal(calls, _web.Calls.Count);
        // When he drives one of them it is the same car, and nothing is loaded twice.
        await Look(shelf, InFerrari);
        Assert.Equal(calls, _web.Calls.Count);
        Assert.Contains("1 to 7", shelf.TextFor("bmwm4gt3", "BMW M4 GT3 with another name"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_manual_of_the_driven_car_is_loaded_once_and_then_left_alone_for_a_week()
    {
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3") + Link(Files + "2024/03/SRX_Manual_V3.pdf", "SRX")).On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\""));
        var shelf = Shelf();
        await Look(shelf, InFerrari);
        var manual = Assert.Single(shelf.All);
        Assert.Equal(("Ferrari 296 GT3", "Ferrari-296-GT3-V4.pdf", ""), (manual.Car, manual.File, manual.Problem));
        Assert.Contains("a higher number is stiffer", shelf.TextOf(manual), StringComparison.Ordinal);

        // Nothing more is asked for, not even after the app was started again. The test has no more answers.
        _now = _now.AddDays(6);
        await Look(shelf, InFerrari);
        shelf = Shelf();
        await Look(shelf, InFerrari);
        Assert.Equal(2, _web.Calls.Count);
        Assert.Single(shelf.All);
        // Nothing was sent, only asked for.
        Assert.All(_web.Calls, call => Assert.Equal(("GET", 0, 0), (call.Method, call.Body.Length, call.Headers.Count)));
    }

    [Fact]
    public async Task A_new_version_tells_what_has_changed_and_the_old_one_stays()
    {
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\""));
        var shelf = Shelf();
        await Look(shelf, InFerrari);

        // The same address: the server is only asked whether there is something new.
        _now = _now.AddDays(7);
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, 304, "");
        await Look(shelf, InFerrari);
        Assert.Equal("\"a\"", _web.Calls.Last().Headers.Single(header => header.Name == "If-None-Match").Value);
        Assert.Single(shelf.All);

        // A new address with a new number behind the name.
        _now = _now.AddDays(7);
        _web.On(Page, 200, Link(NewFerrari, "Ferrari 296 GT3")).On(NewFerrari, _ => Pdf(Manual("0 to 12"), "\"b\""));
        await Look(shelf, InFerrari);
        Assert.Equal(["Ferrari-296-GT3-V4.pdf", "Ferrari-296-GT3-V5.pdf"], shelf.All.Select(manual => manual.File));
        Assert.Equal(["Rear, anti-roll bar: range changed from 1-10 to 0-12"], shelf.All[1].Changes);
        Assert.Contains("1 to 10", shelf.TextOf(shelf.All[0]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_manual_that_is_newer_than_our_facts_is_compared_with_the_one_they_come_from()
    {
        _web.On(Page, 200, Link(NewFerrari, "Ferrari 296 GT3")).On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\"")).On(NewFerrari, _ => Pdf(Manual("0 to 12"), "\"b\""));
        var shelf = Shelf();
        await Look(shelf, InFerrari);
        Assert.Equal(["Ferrari-296-GT3-V4.pdf", "Ferrari-296-GT3-V5.pdf"], shelf.All.Select(manual => manual.File));
        Assert.Equal(["Rear, anti-roll bar: range changed from 1-10 to 0-12"], shelf.All[1].Changes);
    }

    [Fact]
    public async Task When_the_old_version_is_gone_the_new_one_is_still_loaded()
    {
        _web.On(Page, 200, Link(NewFerrari, "Ferrari 296 GT3")).On(Ferrari, 404, "").On(NewFerrari, _ => Pdf(Manual("0 to 12"), "\"b\""));
        var shelf = Shelf();
        await Look(shelf, InFerrari);
        Assert.Equal("Ferrari-296-GT3-V5.pdf", shelf.All.Single().File);
        Assert.Empty(shelf.All[0].Changes);
    }

    [Fact]
    public async Task The_same_file_under_another_address_or_mark_is_no_new_version()
    {
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\""));
        var shelf = Shelf();
        await Look(shelf, InFerrari);
        _now = _now.AddDays(7);
        _web.On(Page, 200, Link(NewFerrari, "Ferrari 296 GT3")).On(NewFerrari, _ => Pdf(Manual("1 to 10"), "\"b\""));
        await Look(shelf, InFerrari);
        Assert.Equal((NewFerrari, "\"b\"", "Ferrari-296-GT3-V4.pdf"), (shelf.All.Single().Address, shelf.All[0].Mark, shelf.All[0].File));
        Assert.Equal(["Ferrari-296-GT3-V4.pdf", "Ferrari-296-GT3-V4.pdf.txt", "manuals.json", "manuals.json.bak"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task Nothing_is_loaded_while_he_drives_and_a_download_stops_when_he_starts()
    {
        var shelf = Shelf();
        _drives = true;
        await Look(shelf, InFerrari);
        Assert.Empty(_web.Calls);

        _drives = false;
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, _ =>
        {
            _drives = true;
            return Pdf(Manual("1 to 10"), "\"a\"");
        });
        await Look(shelf, InFerrari);
        Assert.Empty(shelf.All);
        Assert.Equal(["manuals.json", "manuals.json.bak"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order());

        // Back in the garage it begins again at once, without asking for the page a second time.
        _drives = false;
        _web.On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\""));
        await Look(shelf, InFerrari);
        Assert.Single(shelf.All);
        Assert.Equal(1, _web.Calls.Count(call => call.Address == Page));
    }

    [Fact]
    public async Task Without_internet_it_tries_again_the_next_day_and_not_every_second()
    {
        _web.On(Page, _ => throw new WebFault(WebFaultKind.NoConnection, "no internet"));
        var shelf = Shelf();
        for (var i = 0; i < 5; i++) await Look(shelf, InFerrari);
        Assert.Single(_web.Calls);
        _now = _now.AddDays(1);
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\""));
        await Look(shelf, InFerrari);
        Assert.Single(shelf.All);
        // A clock that was wrong for a while does not stop the search for years.
        _now = _now.AddYears(-3);
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, 304, "");
        await Look(shelf, InFerrari);
        Assert.Equal(5, _web.Calls.Count);
    }

    [Fact]
    public async Task When_the_page_has_changed_beyond_recognition_the_known_address_still_works()
    {
        _web.On(Page, 200, "<html>We are rebuilding this page.</html>").On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\""));
        var shelf = Shelf();
        await Look(shelf, InFerrari);
        Assert.Single(shelf.All);
    }

    [Fact]
    public async Task A_page_that_has_moved_is_followed_but_never_without_encryption()
    {
        _web.On(Page, 301, "", new WebHeader("Location", "/manuals/")).On("https://www.iracing.com/manuals/", 200, Link(Ferrari, "Ferrari 296 GT3"))
            .On(Ferrari, 302, "", new WebHeader("Location", "http://example.com/x.pdf"));
        var shelf = Shelf();
        await Look(shelf, InFerrari);
        Assert.Empty(shelf.All);
        Assert.Equal(3, _web.Calls.Count);
    }

    [Fact]
    public async Task What_is_no_PDF_is_thrown_away_and_a_scan_is_kept_with_a_word_about_it()
    {
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, 200, "<html>Please log in</html>");
        var shelf = Shelf();
        await Look(shelf, InFerrari);
        Assert.Empty(shelf.All);
        Assert.Equal(["manuals.json", "manuals.json.bak"], Directory.GetFiles(_folder).Select(Path.GetFileName).Order());

        _now = _now.AddDays(7);
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, _ => Pdf(new ManualsPdfMaker().Pages("q 600 0 0 800 0 0 cm /Im1 Do Q").Done(), "\"s\""));
        await Look(shelf, InFerrari);
        Assert.Equal("This PDF has no readable text.", shelf.All.Single().Problem);
        Assert.Equal("", shelf.TextOf(shelf.All[0]));
    }

    [Fact]
    public async Task A_lost_list_of_manuals_does_not_double_the_files()
    {
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\""));
        await Look(Shelf(), InFerrari);
        foreach (var file in Directory.GetFiles(_folder, "manuals.json*")) File.WriteAllText(file, "{ broken");
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\""));
        var shelf = Shelf();
        Assert.Empty(shelf.All);
        await Look(shelf, InFerrari);
        Assert.Equal("Ferrari-296-GT3-V4.pdf", shelf.All.Single().File);
        Assert.Single(Directory.GetFiles(_folder, "*.pdf"));
        // The user cleans up himself: what is gone is no longer listed.
        File.Delete(Path.Combine(_folder, "Ferrari-296-GT3-V4.pdf"));
        Assert.Empty(Shelf().All);
    }

    [Theory]
    [InlineData("""{ "Manuals": null }"""), InlineData("""{ "NextLook": null, "Page": null }"""), InlineData("""{ "Manuals": [{ "File": null, "Car": "Ferrari 296 GT3" }] }"""), InlineData("[]")]
    public async Task A_list_of_manuals_that_makes_no_sense_begins_anew(string list)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "manuals.json"), list);
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\""));
        var shelf = Shelf();
        await Look(shelf, InFerrari);
        Assert.Equal("Ferrari-296-GT3-V4.pdf", shelf.All.Single().File);
    }

    [Fact]
    public async Task A_server_in_trouble_is_asked_again_the_next_day()
    {
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, 503, "Try later");
        var shelf = Shelf();
        await Look(shelf, InFerrari);
        _now = _now.AddDays(1);
        _web.On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\""));
        await Look(shelf, InFerrari);
        Assert.Single(shelf.All);
    }

    [Fact]
    public async Task A_call_that_breaks_off_by_itself_is_not_made_again_every_second()
    {
        _web.On(Page, _ => throw new TaskCanceledException());
        var shelf = Shelf();
        for (var i = 0; i < 3; i++) await Look(shelf, InFerrari);
        Assert.Single(_web.Calls);
    }

    // ---- which manual belongs to which car ----

    [Theory]
    [InlineData("Ferrari 296 GT3", "ferrari296gt3", NewFerrari)]
    [InlineData("Aston Martin Valkyrie", "newvalkyrie", Files + "2027/01/Valkyrie-V1.pdf")]
    [InlineData("Lamborghini Temerario GT3", "lamborghinitemerariogt3", Files + "2027/02/Temerario.pdf")]
    [InlineData("Ferrari 296 GT3 Evo", "ferrari296gt3evo", "")]
    [InlineData("SRX", "newsrx", "")]
    public void A_new_car_finds_its_manual_by_name_but_never_that_of_a_similar_car(string name, string path, string address)
    {
        var links = ManualPage.Links(Link(Files + "2024/06/Ferrari-296-Challenge.pdf", "Ferrari 296 Challenge") + Link(Ferrari, "Ferrari 296 GT3") + Link(NewFerrari, "Ferrari 296 GT3")
            + Link(Files + "2027/01/Valkyrie-V1.pdf", "Aston Martin Valkyrie AMR&#8209;LMH &amp; GTP") + Link(Files + "2024/03/SRX_Manual_V3.pdf", "SRX")
            + Link("https://example.com/Aston-Martin.pdf", "Aston Martin Valkyrie")
            + Link(Files + "2027/02/Temerario.pdf", "Lamborghini <strong>Temerario GT3</strong>") + $"<a href=\"{Files}2027/02/Temerario.pdf\">Download</a>"
            + "<a href=\"https://www.iracing.com/shop/\">Shop</a><a href=\"broken");
        Assert.Equal(6, links.Count);
        Assert.Equal(address, ManualPage.For(links, Cars.Find(path)?.ManualUrl ?? "", name));
        // Whatever it is called: the user has chosen this one himself.
        Assert.Equal("https://example.com/Ferrari-296-GT3-V9.pdf", ManualPage.For(links, "https://example.com/Ferrari-296-GT3-V9.pdf", name));
    }

    [Fact]
    public async Task Only_iRacing_publishes_manuals()
    {
        var shelf = Shelf();
        // The name alone would find the manual of iRacing's car.
        await Look(shelf, new PlayerCarInfo { Path = "Porsche 963", Name = "Porsche 963" }, Sim.LeMansUltimate);
        await Look(shelf, PlayerCarInfo.Unknown);
        Assert.Empty(_web.Calls);
    }

    // ---- the user's own PDFs ----

    [Fact]
    public async Task A_PDF_of_the_user_is_copied_and_a_useless_one_is_not_kept()
    {
        var shelf = Shelf();
        var own = Directory.CreateDirectory(Path.Combine(_folder, "own")).FullName;
        var (guide, scan) = (Path.Combine(own, "My guide.pdf"), Path.Combine(own, "scan.pdf"));
        File.WriteAllBytes(guide, Manual("1 to 10"));
        File.WriteAllBytes(scan, new ManualsPdfMaker().Pages("").Done());
        Assert.Equal("", await shelf.AddAsync(guide, "Porsche 963"));
        // Pressed twice, then the same guide for another car, then another guide with the same name.
        Assert.Equal("", await shelf.AddAsync(guide, "Porsche 963"));
        Assert.Equal("", await shelf.AddAsync(guide, "BMW M Hybrid V8"));
        File.WriteAllBytes(guide, Manual("1 to 12"));
        Assert.Equal("", await shelf.AddAsync(guide, "Porsche 963"));
        Assert.Equal("This PDF has no readable text.", await shelf.AddAsync(scan, "Porsche 963"));
        Assert.StartsWith("The file could not be copied.", await shelf.AddAsync(Path.Combine(own, "gone.pdf"), "Porsche 963"), StringComparison.Ordinal);
        Assert.Equal([("Porsche 963", "My guide.pdf", ""), ("BMW M Hybrid V8", "My guide.pdf", ""), ("Porsche 963", "My guide (2).pdf", "")],
            shelf.All.Select(manual => (manual.Car, manual.File, manual.Address)));
        Assert.Equal(2, Directory.GetFiles(_folder, "*.pdf").Length);
        Assert.Equal(3, Shelf().All.Count);
        Assert.Empty(_web.Calls);
    }

    [Fact]
    public async Task The_manual_he_has_added_himself_does_not_stand_there_twice_after_it_was_loaded()
    {
        var shelf = Shelf();
        var own = Directory.CreateDirectory(Path.Combine(_folder, "own")).FullName;
        File.WriteAllBytes(Path.Combine(own, "Ferrari-296-GT3-V4.pdf"), Manual("1 to 10"));
        await shelf.AddAsync(Path.Combine(own, "Ferrari-296-GT3-V4.pdf"), "Ferrari 296 GT3");
        _web.On(Page, 200, Link(Ferrari, "Ferrari 296 GT3")).On(Ferrari, _ => Pdf(Manual("1 to 10"), "\"a\""));
        await Look(shelf, InFerrari);
        Assert.Equal(("Ferrari-296-GT3-V4.pdf", Ferrari), (shelf.All.Single().File, shelf.All[0].Address));
    }

    // ---- two versions of a text ----

    [Theory]
    [InlineData("Settings 1-9 range from the least help (position 1) to the most (position 9).", "Settings 1-12 range from the least help (position 1) to the most (position 12).", "range changed from 1-9 to 1-12")]
    [InlineData("0 is minimum damping while 11 is maximum damping.", "0 is minimum damping while 18 is maximum damping.", "range changed from 0-11 to 0-18")]
    [InlineData("The angle goes from -4.0° to +4.0°.", "The angle goes from -5.0° to +4.0°.", "range changed from (-4 to 4) to (-5 to 4)")]
    [InlineData("There are 10 positions, ranging from 1 to 10.", "The new dial has more of them: it ranges from 0 to 12!", "range changed from 1-10 to 0-12")]
    [InlineData("The best height is 45.0 mm at the rear. Never below 30 mm.", "The best height is 50.0 mm at the rear. Never below 30 mm.", "45 is now 50")]
    [InlineData("Wing +11: front 40.0 mm. Wing +1: front 17.5 mm.", "Wing 11: front 40 mm. Wing 1: front 20 mm.", "17.5 is now 20")]
    [InlineData("Settings 1-6 are for dry, 7-11 for wet tracks.", "Settings 1-6 are for dry, 7-12 for wet tracks.", "11 is now 12")]
    [InlineData("Settings 1-6 are for dry, 7-11 for wet tracks.", "Pick 1-6 when it is dry. The dial goes on to 12, which is 0-0.", "")]
    [InlineData("Six choices go from 1-1 to 3-3.", "Six choices go from 1-1 to 5-5.", "3 is now 5")]
    [InlineData("Setting 2 is for rain.", "Setting 2 is for the rain and position 7 for snow.", "")]
    [InlineData("The bar is  stiff at 5.", "The bar is stiff at 5.", "")]
    public void Changed_numbers_are_found_and_changed_words_are_not_reported(string before, string now, string change)
    {
        static string Text(string about) => $"CAR | USER MANUAL\t7\nCHASSIS\nFRONT\nARB BLADES\n{about}\nCAR | USER MANUAL\t8\n\fREAR\nARB BLADES\nThe same bar from 1 to 3.\n";
        Assert.Equal(change.Length == 0 ? [] : [$"Front, ARB blades: {change}"], ManualText.Changes(Text(before), Text(now)));
        Assert.Empty(ManualText.Changes(Text(now), Text(now)));
    }

    [Fact]
    public void A_heading_with_too_many_spaces_is_still_a_heading()
    {
        static string Text(int most) => $" REAR  WING:\nThe angle goes from 1 to {most}.\n";
        Assert.Equal(["Rear wing: range changed from 1-10 to 1-12"], ManualText.Changes(Text(10), Text(12)));
    }

    [Fact]
    public void Sections_know_their_chapter()
    {
        var sections = ManualText.Sections("TABLE OF CONTENTS\nDampers »\t17\nCAR | OPTIONS\nDAMPERS\nFRONT HEAVE\nLS COMPRESSION:\nHow the car\nCAR | USER MANUAL\t3\n\fCAR | OPTIONS\nsettles.\n"
            + "HS COMPRESSION\nKerbs.\nREAR\nLS COMPRESSION\nThe rear.\nCAR | USER MANUAL\t4\n\fCAR | TIPS\nBASELINE\nEasy to drive.\n");
        // With the page on which each of them begins.
        Assert.Equal([new("FRONT HEAVE, LS COMPRESSION", "How the car settles.", 1), new("FRONT HEAVE, HS COMPRESSION", "Kerbs.", 2), new("REAR, LS COMPRESSION", "The rear.", 2), new("BASELINE", "Easy to drive.", 3)], sections);
    }

    /// <summary>An invented manual with the headings that real ones have.</summary>
    private const string Invented = "RACER | USER MANUAL\t1\n\fRACER | GARAGE\nFRONT\nHEAVE SPRING\nIt holds the nose up.\nARB BLADES\nOne is soft, five is stiff.\nREAR\nWING ANGLE\nMore angle, more grip.\nRACER | USER MANUAL\t2\n"
        + "\fRACER | GARAGE\nFRONT CORNERS\nSPRING RATE\nThe spring of one wheel.\nLS COMP DAMPING\nFor slow movements of the shock.\nTIRE DATA\nCOLD PRESSURES\nBefore the first lap.\nRACER | USER MANUAL\t3\n";

    [Theory]
    [InlineData("What does the manual say about the third spring?", "FRONT, HEAVE SPRING", 2, true)]
    [InlineData("the front bar", "FRONT, ARB BLADES", 2, true)]
    [InlineData("rear wing", "REAR, WING ANGLE", 2, true)]
    [InlineData("low speed compression", "FRONT CORNERS, LS COMP DAMPING", 3, true)]
    [InlineData("the dampers", "FRONT CORNERS, LS COMP DAMPING", 3, true)]
    [InlineData("tyre pressure", "TIRE DATA, COLD PRESSURES", 3, true)]
    // Only near: this car has no spring perch.
    [InlineData("spring perch", "FRONT CORNERS, SPRING RATE", 3, false)]
    public void What_he_asks_for_is_found_under_the_name_the_manual_uses(string asked, string title, int page, bool isNamed)
    {
        var (section, named) = ManualText.Find(Invented, asked)[0];
        Assert.Equal((title, page, isNamed), (section.Title, section.Page, named));
    }

    [Theory]
    [InlineData("the coffee machine")]
    // A bump stop is no damper.
    [InlineData("bump stops")]
    [InlineData("what does the manual say")]
    public void What_the_manual_does_not_know_is_not_found(string asked) => Assert.Empty(ManualText.Find(Invented, asked));

    [Fact]
    public async Task The_text_for_a_car_comes_from_its_newest_manual_that_can_be_read()
    {
        var shelf = Shelf();
        Assert.Equal("", shelf.TextFor("acuraarx06gtp", "Acura ARX-06"));
        var own = Directory.CreateDirectory(Path.Combine(_folder, "own")).FullName;
        File.WriteAllBytes(Path.Combine(own, "one.pdf"), Manual("1 to 5"));
        File.WriteAllBytes(Path.Combine(own, "two.pdf"), Manual("1 to 7"));
        Assert.Equal("", await shelf.AddAsync(Path.Combine(own, "one.pdf"), "Acura ARX-06"));
        Assert.Equal("", await shelf.AddAsync(Path.Combine(own, "two.pdf"), "Acura ARX-06"));
        Assert.Contains("1 to 7", shelf.TextFor("acuraarx06gtp", "Acura ARX-06"));
        File.Delete(shelf.PathOf(shelf.All[^1]) + ".txt");
        Assert.Contains("1 to 5", shelf.TextFor("acuraarx06gtp", "Acura ARX-06"));
        Assert.Equal("", shelf.TextFor("", "Another car"));
    }
}
