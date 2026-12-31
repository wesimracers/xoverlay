using System.Text;
using Wsr.Core.Drawing;
using Wsr.Core.Settings;
using Wsr.Core.Shops;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>Setups from shops: what is sorted, what needs an answer, the driver's shops, and programs of others that fetch.</summary>
public sealed partial class SetupPage
{
    // private const string Manual = "https://github.com/wesimracers/xoverlay/blob/HEAD/docs/SHOPS.md";  // 261226-224151 CLA
    private const string Manual = "https://github.com/wesimracers/overlay/blob/HEAD/docs/SHOPS.md";  // 261226-224151 CLA
    private const int MostQuestions = 5, FewPlaced = 6;
    /// <summary>Seconds. An add-on that he puts into its folder now shows up by itself, and so do the lines of one that runs.</summary>
    private const double Glance = 1;
    private static string? _textForAi;
    private readonly Dictionary<long, Choices> _choices = [];
    private readonly Dictionary<string, (string Name, string Password)> _logins = [];
    private double _glancedAt = double.NegativeInfinity;
    private bool _showsAllPlaced;

    /// <summary>What he has chosen for a question so far.</summary>
    private sealed class Choices
    {
        public string Car = "", Track = "";
        public bool AllCars, AllTracks;
    }

    private void DrawShops(Ui ui, IAppModel app, ShopDesk shops)
    {
        var view = shops.View;
        if (ui.Filter.Length > 0)
        {
            using (ui.Card("Setups from shops"))
            {
                DrawSwitches(ui, app, shops);
                if (!ui.RowButton("Shops and add-ons", $"{string.Join(", ", SetupShops.All.Select(shop => shop.Name))}. A button for each new race week, and programs that fetch setups.", "Open")) return;
            }
            (shops.OpensPage, ui.GoTo) = (true, "Setup");
            return;
        }
        if (ui.Host.Clock - _glancedAt > Glance)
        {
            if (double.IsInfinity(_glancedAt)) shops.Look();
            else shops.LookForNewAddOns();
            _glancedAt = ui.Host.Clock;
        }
        if (view.Problem.Length > 0) ui.Notice(view.Problem, UiTheme.Warn, Shapes.Info);
        DrawQuestions(ui, shops, view);
        using (ui.Card("Downloads"))
        {
            if (!view.HasGame)
            {
                ui.Paragraph("No folder for setups was found. Start iRacing or Le Mans Ultimate once, then it is there.", UiTheme.Soft);
                ui.Space(6);
            }
            if (shops.Wish == SortWish.NotAsked) DrawOffer(ui, shops, view);
            else DrawSwitches(ui, app, shops);
            if (shops.Wish == SortWish.Yes && ui.More() && ui.RowButton("What lies in your downloads already", "The setups and lap files among them get a copy in their folders, too.", "Sort them")) Ask(ui, shops.SortOldOnes);
        }
        DrawPlaced(ui, shops, view);
        // DrawMine(ui, app);  // 261226-163145 CLA
        DrawMine(ui, app, shops);  // 261226-163145 CLA
        DrawAddOns(ui, app, shops, view);
    }

    private static void DrawSwitches(Ui ui, IAppModel app, ShopDesk shops)
    {
        var sorts = shops.Wish == SortWish.Yes;
        if (ui.Toggle("Sort what I download", ref sorts, "New setups and lap files in your Windows folder Downloads get a copy where the game looks for them. The download itself stays, and nothing of yours is overwritten.")) shops.Sort(sorts ? SortWish.Yes : SortWish.No);
        // if (ui.Toggle("Short names", ref app.Settings.Shops.ShortNames, "E_261222_SAFE instead of the name from the shop: E for endurance, R for race, Q for qualifying, W for wet, and the Tuesday of the race week.")) app.Save();  // 261226-174142 CLA
        if (ui.Toggle("Short names", ref app.Settings.Shops.ShortNames, "R_261222_F67_MOSTLY_CLOUDY_H71_W10 instead of the name from the shop: R for race, E for endurance, Q for qualifying, W for wet, the Tuesday of the race week, and the weather when the shop tells it. One of each kind in a week, and its safe one with _SAFE behind it.")) app.Save();  // 261226-201731 CLA
        if (ui.Toggle("Without notes", ref app.Settings.Shops.WithoutNotes, "What the shop has written into the notes of an iRacing setup does not come along. The values stay as they are, and your download keeps its notes.", also: "clean remove clear text sto")) app.Save();
    }

    /// <summary>Here and on Home, until he has decided.</summary>
    internal static void DrawOffer(Ui ui, ShopDesk shops, ShopView view)
    {
        ui.Paragraph(view.Offered switch
        {
            0 => "When you download setups or lap files, shall wesimracers put a copy where the game looks for them? The download itself stays, and nothing of yours is overwritten.",
            1 => "1 new setup is in your downloads. Shall wesimracers put a copy where the game looks for it, now and from now on?",
            var many => $"{many} new setups are in your downloads. Shall wesimracers put a copy where the game looks for them, now and from now on?",
        });
        ui.Space(4);
        var answer = ui.Buttons(("Yes, sort my setups", ButtonLook.Primary), ("No", ButtonLook.Normal));
        if (answer >= 0) Ask(ui, () => shops.Sort(answer == 0 ? SortWish.Yes : SortWish.No));
    }

    // ---- questions ----

    private void DrawQuestions(Ui ui, ShopDesk shops, ShopView view)
    {
        foreach (var answered in _choices.Keys.Where(id => view.Waiting.All(question => question.Id != id)).ToArray()) _choices.Remove(answered);
        foreach (var question in view.Waiting.OrderBy(question => question.Missing.Length > 0).Take(MostQuestions))
            using (ui.Scope(question.Id.ToString())) DrawQuestion(ui, shops, question);
        if (view.Waiting.Count <= MostQuestions) return;
        using var card = ui.Card($"{Format.Count(view.Waiting.Count - MostQuestions, "more question")} after these", "Without an answer the files stay in your downloads.");
        if (ui.Button("Leave all of them", ButtonLook.Normal)) Ask(ui, shops.LeaveAll);
    }

    private void DrawQuestion(Ui ui, ShopDesk shops, WaitingView question)
    {
        const int fewFiles = 3, few = 4;
        var (these, them) = question.Files.Count == 1 ? ("is this file", "it") : ("are these files", "them");
        var (knowsCar, knowsTrack) = (question.Car.Length > 0, question.Track.Length > 0);
        using var card = ui.Card(question.Missing.Length > 0 ? "Waiting for the game" : knowsCar ? $"On which track {these} for the {question.Car}?" : knowsTrack ? $"For which car {these}, at {question.Track}?" : $"For which car and track {these}?", question.From.Length > 0 ? $"From {question.From}" : "");
        ui.Paragraph(string.Join('\n', question.Files.Take(fewFiles)) + (question.Files.Count > fewFiles ? $"\nand {question.Files.Count - fewFiles} more" : ""));
        ui.Space(6);
        if (question.Missing.Length > 0)
        {
            ui.Paragraph(question.Missing, UiTheme.Soft);
            if (ui.Button($"Forget {them}", ButtonLook.Quiet)) Ask(ui, () => shops.Leave(question.Id));
            return;
        }
        if (!_choices.TryGetValue(question.Id, out var chosen)) _choices[question.Id] = chosen = new Choices();
        // "Porsche Cup" can be the old or the new one: then one click is enough.
        if (knowsCar != knowsTrack && !(knowsCar ? chosen.AllTracks : chosen.AllCars) && (knowsCar ? question.Tracks : question.Cars).Where(one => one.IsLikely).ToList() is { Count: > 0 and <= few } likely)
        {
            var answer = ui.Buttons([.. likely.Select(one => (one.Name, ButtonLook.Normal)), (knowsCar ? "Another track" : "Another car", ButtonLook.Quiet), ($"Leave {them}", ButtonLook.Quiet)]);
            if (answer < 0) return;
            if (answer < likely.Count) Ask(ui, () => shops.Answer(question.Id, knowsCar ? "" : likely[answer].Id, knowsCar ? likely[answer].Id : ""));
            else if (answer == likely.Count) (chosen.AllCars, chosen.AllTracks) = (true, ui.Changed());
            else Ask(ui, () => shops.Leave(question.Id));
            return;
        }
        var line = ui.Take(ui.Px(40));
        var gap = ui.Px(12);
        var width = knowsCar || knowsTrack ? Math.Min(line.Width, ui.Px(420)) : (line.Width - gap) / 2;
        var place = new Box(line.X, line.Y + ui.Px(2), width, ui.Px(32));
        if (!knowsCar)
        {
            Choose(ui, place, "Car", "Another car", question.Cars, ref chosen.Car, ref chosen.AllCars);
            place = place with { X = place.Right + gap };
        }
        if (!knowsTrack) Choose(ui, place, "Track", "Another track", question.Tracks, ref chosen.Track, ref chosen.AllTracks);
        line = ui.Take(ui.Px(42));
        var (put, leave) = ($"Put {them} there", $"Leave {them}");
        var box = new Box(line.X, line.Y + ui.Px(4), ui.ButtonWidth(put, -1), ui.Px(34));
        if (ui.ButtonAt(box, put, ButtonLook.Primary, enabled: (knowsCar || chosen.Car.Length > 0) && (knowsTrack || chosen.Track.Length > 0))) Ask(ui, () => shops.Answer(question.Id, chosen.Car, chosen.Track));
        if (ui.ButtonAt(new Box(box.Right + ui.Px(8), box.Y, ui.ButtonWidth(leave, -1), box.Height), leave, ButtonLook.Quiet)) Ask(ui, () => shops.Leave(question.Id));
    }

    /// <summary>The likely ones, and as the last entry the way to all others.</summary>
    private static void Choose(Ui ui, Box box, string name, string more, IReadOnlyList<Candidate> all, ref string chosen, ref bool showsAll)
    {
        const string another = "?";
        var shown = all.Where(one => one.IsLikely).Select(one => (one.Id, one.Name)).ToList();
        if (showsAll || shown.Count == 0) shown = [.. all.Select(one => (one.Id, one.Name))];
        else if (shown.Count < all.Count) shown.Add((another, more));
        var wish = chosen;
        if (!ui.ChoiceAt(box, name, ref wish, shown, $"{name}?")) return;
        if (wish == another) (chosen, showsAll) = ("", true);
        else chosen = wish;
    }

    // ---- what lies there now ----

    private void DrawPlaced(Ui ui, ShopDesk shops, ShopView view)
    {
        if (view.Placed.Count == 0) return;
        using var card = ui.Card("Lately put in place", view.Placed.Any(placed => placed.NeedsGarage) ? "Load each of them once in the garage of iRacing, without driving. Then all its values are known here." : "");
        foreach (var placed in view.Placed.Take(_showsAllPlaced ? view.Placed.Count : FewPlaced)) DrawBatch(ui, shops, placed, placed.Text, $"folder {placed.Place}, ");
        if (view.Placed.Count > FewPlaced && !_showsAllPlaced && ui.Button($"Show all {view.Placed.Count}", ButtonLook.Quiet)) _showsAllPlaced = ui.Changed();
    }

    /// <param name="where">The folder, unless the text says it.</param>
    internal static void DrawBatch(Ui ui, ShopDesk shops, PlacedView placed, string text, string where = "")
    {
        using var scope = ui.Scope(placed.Id.ToString());
        if (ui.RowButton(text, Format.Capital($"{(placed.From.Length > 0 ? $"from {placed.From}, " : "")}{where}{AfterRacePage.When(placed.At)}"), "Undo", ButtonLook.Quiet)) Ask(ui, () => shops.TakeBack(placed.Id));
    }

    // ---- shops ----

    // private static void DrawMine(Ui ui, IAppModel app)  // 261226-163145 CLA
    private static void DrawMine(Ui ui, IAppModel app, ShopDesk shops)  // 261226-163145 CLA
    {
        var mine = app.Settings.Shops.Mine;
        // using var card = ui.Card("Your shops", "Home reminds you of them when a new race week begins, on Tuesday. The app itself never visits them.");  // 261226-163145 CLA
        // removed  261226-163145 CLA
        using var card = ui.Card("Your shops", "Open the page of your shop and download there in your browser, as always. The app itself never visits a shop: it waits for your downloads and puts a copy of them where the game looks. Home reminds you when a new race week begins, on Tuesday.");
        var clicked = ui.Chips("shops", [.. SetupShops.All.Select(shop => shop.Name)], i => mine.Contains(SetupShops.All[i].Id));
        if (clicked >= 0)
        {
            var id = SetupShops.All[clicked].Id;
            if (!mine.Remove(id)) mine.Add(id);
            app.Save();
            ui.Changed();
        }
        if (mine.Count > 0 && shops.Wish != SortWish.Yes) ui.Notice("Sorting is off, so what you download stays in your downloads. Switch it on in the card Downloads above.", UiTheme.Warn, Shapes.Info);
        foreach (var shop in SetupShops.All.Where(shop => mine.Contains(shop.Id)))
            if (ui.RowButton(shop.Name, AboutOf(shop), "Open its page")) ui.Host.OpenLink(shop.Page);
    }

    /// <summary>What he can expect from the shop and what not from us. What its program does we know only from the shop itself.</summary>
    private static string AboutOf(SetupShop shop) => string.Join(' ', new[]
    {
        shop.Program.Length > 0 ? $"{shop.Name} says that {shop.Program}." : "",
        shop.ForbidsRobots ? "Its terms forbid other programs to fetch there, so this app asks for no login." : "",
    }.Where(sentence => sentence.Length > 0));

    // ---- add-ons ----

    private void DrawAddOns(Ui ui, IAppModel app, ShopDesk shops, ShopView view)
    {
        using (ui.Card("Add-ons", "Programs that fetch setups from a shop for you once a week, with your own login there. Anybody can write one, an AI too. This app comes without any."))
        {
            if (ui.RowButton("Let an AI write one", "Copies a text for any AI. Write the name of your shop into its first line.", "Copy the text"))
            {
                ui.Host.WriteClipboard(_textForAi ??= TextForAi());
                ui.Toast("Copied. Paste it into the AI that you use.");
            }
            if (ui.RowButton("Folder for add-ons", "Every add-on is a folder in there. Unpack it, and it shows up here.", "Open"))
            {
                Directory.CreateDirectory(shops.AddOnFolder);
                ui.Host.OpenLink(shops.AddOnFolder);
            }
            if (ui.RowButton("How they work", "What they get, what they give back, and how to try one.", "Read")) ui.Host.OpenLink(Manual);
        }
        foreach (var one in view.AddOns)
            using (ui.Scope(one.AddOn.Id))
            using (ui.Card(one.AddOn.Name, one.AddOn.Address))
            {
                if (one.AddOn.Problem.Length > 0) ui.Paragraph(one.AddOn.Problem, UiTheme.Warn);
                else if (one.IsAllowed) DrawAllowed(ui, app, shops, one);
                else DrawConsent(ui, shops, one);
            }
    }

    /// <summary>What a foreign program may do, before it does it for the first time and after every change.</summary>
    private static void DrawConsent(Ui ui, ShopDesk shops, AddOnView one)
    {
        var addOn = one.AddOn;
        if (one.WasAllowed) ui.Paragraph("Its files are not the ones any more that you have allowed.", UiTheme.Warn);
        ui.Notice("This add-on is not part of wesimracers. It can do everything you can do on this PC. Allow it only if you have read it or trust who wrote it.", UiTheme.Warn, Shapes.Warning);
        if (SetupShops.ById(SetupShops.OfAddress(addOn.Address)) is { ForbidsRobots: true } shop) ui.Paragraph($"{shop.Name} forbids programs that fetch by themselves, unless it has allowed yours in writing. Without that you risk your account there.");
        ui.Paragraph($"It has {Format.Count(addOn.Files, "file")} and starts {addOn.How}.{(addOn.NeedsLogin ? " It needs your name and your password for the shop, and gets both." : "")}", UiTheme.Soft);
        ui.Space(4);
        switch (ui.Buttons(("Look at its files", ButtonLook.Normal), ("Allow it", ButtonLook.Normal)))
        {
            case 0: ui.Host.OpenLink(addOn.Folder); break;
            case 1: Ask(ui, () => shops.Allow(addOn.Id, addOn.Print)); break;
        }
    }

    private void DrawAllowed(Ui ui, IAppModel app, ShopDesk shops, AddOnView one)
    {
        var id = one.AddOn.Id;
        if (one.AddOn.NeedsLogin) DrawLogin(ui, shops, one);
        if (ui.Row("Fetches", "Later when the PC was off, and never while a game runs.", 340, out var place))
        {
            const int never = -1;
            var when = shops.TimeOf(one.AddOn);
            var (day, hour) = (when.On ? (int)when.Day : never, when.Hour);
            var half = (place.Width - ui.Px(8)) / 2;
            var box = new Box(place.X, place.Y + ((place.Height - ui.Px(32)) / 2), half, ui.Px(32));
            var changed = ui.ChoiceAt(box, "Day", ref day, [(never, "When I ask"), .. Enum.GetValues<DayOfWeek>().Select(known => ((int)known, $"Every {known}"))]);
            if (day != never) changed |= ui.ChoiceAt(box with { X = place.Right - half }, "Hour", ref hour, [.. Enumerable.Range(0, 24).Select(full => (full, $"from {full}:00"))]);
            if (changed)
            {
                app.Settings.Shops.Fetch[id] = new FetchTime { On = day != never, Day = day != never ? (DayOfWeek)day : when.Day, Hour = hour };
                app.Save();
            }
        }
        var isWaiting = one.AddOn.NeedsLogin && !one.HasLogin;
        var said = one.IsRunning ? "Fetching now." : one.Result.Length > 0 ? one.Started == default ? one.Result : $"{Format.Capital(AfterRacePage.When(one.Started))}: {one.Result}" : isWaiting ? "Enter the login first." : "It has not run yet.";
        if (ui.RowButton("This week", shops.MayFetch || one.IsRunning ? said : $"{said} It waits until no game runs.", one.IsRunning ? "Stop" : "Fetch now", enabled: one.IsRunning || (shops.MayFetch && !isWaiting && !shops.View.AddOns.Any(other => other.IsRunning))))
            Ask(ui, one.IsRunning ? shops.StopFetching : () => shops.Fetch(id));
        foreach (var line in one.Said) ui.Paragraph(line, UiTheme.Soft, ui.Small);
        switch (ui.Buttons(("Look at its files", ButtonLook.Quiet), ("Do not allow it any more", ButtonLook.Quiet)))
        {
            case 0: ui.Host.OpenLink(one.AddOn.Folder); break;
            case 1: Ask(ui, () => shops.Forbid(id)); break;
        }
    }

    /// <summary>Kept as soon as both are there, and never shown again.</summary>
    private void DrawLogin(Ui ui, ShopDesk shops, AddOnView one)
    {
        var id = one.AddOn.Id;
        if (one.HasLogin)
        {
            if (ui.RowButton("Your login", "Kept encrypted for your Windows user. Only this add-on gets it, when it runs.", "Forget it", ButtonLook.Quiet)) Ask(ui, () => shops.KeepLogin(id, null, null));
            return;
        }
        var (name, password) = _logins.GetValueOrDefault(id, ("", ""));
        ui.TextBox("Your name or mail address there", ref name, "", $"For {one.AddOn.Address}");
        ui.TextBox("Your password there", ref password, "", "Kept encrypted for your Windows user. Only this add-on gets it, when it runs.", secret: true);
        _logins[id] = (name, password);
        if (name.Length == 0 || password.Length == 0) return;
        _logins.Remove(id);
        ui.Toast(shops.KeepLogin(id, name, password) ? "Your login is saved." : "Windows could not save this. It counts until you close the app. Is the drive full?");
        ui.WakeIn(0.1);
    }

    /// <summary>The part of docs/SHOPS.md that is meant for an AI: what stands between its first two lines of three marks.</summary>
    private static string TextForAi()
    {
        const string fence = "```";
        using var file = new StreamReader(typeof(SetupPage).Assembly.GetManifestResourceStream("SHOPS.md")!, Encoding.UTF8);
        var parts = file.ReadToEnd().ReplaceLineEndings("\n").Split($"\n{fence}");
        return parts[1][(parts[1].IndexOf('\n') + 1)..].ReplaceLineEndings();
    }
}
