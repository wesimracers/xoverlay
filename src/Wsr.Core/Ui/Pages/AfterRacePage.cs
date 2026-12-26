using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Review;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>What became of a race: where every second went, what the engineer's calls were worth, and whether the game ran smoothly.</summary>
public sealed class AfterRacePage : Page
{
    public const string Name = "After the race";
    private const int Listed = 15;
    private string _chosen = "", _newest = "";
    /// <summary>Number and name of the other car, empty = the first one.</summary>
    private (string, string) _against;
    private bool _waiting;
    private volatile Saving _saving;
    private readonly SessionWords _words = new();

    private enum Saving : byte { None, Running, Done, Failed }

    /// <summary>The race that another page has asked to see here. Lives with the window, see <see cref="Ui.Kept"/>.</summary>
    internal sealed class Wish
    {
        public string Race = "";
    }

    public override string Title => Name;
    public override string Family => "Race";
    public override string TabName => "After";
    public override int Icon => Shapes.Flag;
    public override double RefreshEvery => _waiting || _words.Waits || _saving == Saving.Running ? 0.2 : 2;

    public override void Draw(Ui ui, IAppModel app)
    {
        // There is nothing here that could be set, so the search finds nothing.
        if (ui.Filter.Length > 0) return;
        var memory = app.Service<IPastRaces>();
        List<SessionRecord> races = [.. memory.Sessions.Where(session => session.Kind == SessionKind.Race)];
        _waiting = races.Count == 0 && !memory.IsComplete;
        var top = ui.Rest;
        ui.PageTitle(Title);
        TellAboutPicture(ui, memory);
        if (races.Count == 0)
        {
            DrawEmpty(ui, app);
            return;
        }
        // After another race that one is what he wants to see.
        if (races[0].Id != _newest) (_newest, _chosen, _against) = (races[0].Id, races[0].Id, default);
        if (ui.Kept<Wish>() is { Race.Length: > 0 } wish) (_chosen, _against, wish.Race) = (wish.Race, default, "");
        // It may have been erased meanwhile.
        if (!races.Exists(race => race.Id == _chosen)) (_chosen, _against) = (races[0].Id, default);
        var listed = races.Where((race, i) => i < Listed || race.Id == _chosen).Select(race => (race.Id, $"{race.Track}, {When(race.At)}")).ToList();
        var width = Math.Clamp((int)listed.Max(race => ui.Body.Measure(race.Item2)) + ui.Px(48), ui.Px(200), ui.Width - ui.Px(180));
        if (listed.Count > 1 && ui.ChoiceAt(new Box(top.Right - width, top.Y + ui.Px(4), width, ui.Px(32)), "Race", ref _chosen, listed)) _against = default;
        if (memory.Open(_chosen) is not { } opened)
        {
            _waiting = true;
            return;
        }
        DrawRace(ui, app, memory, opened);
    }

    private void DrawEmpty(Ui ui, IAppModel app)
    {
        using var card = ui.Card();
        if (_waiting) ui.Paragraph("One moment.", UiTheme.Soft);
        else if (!app.Settings.Recording.On) ui.Paragraph("The data of your races is not kept now, so there is nothing to look back on. You can change that under General.");
        else
        {
            ui.Paragraph("After your first race you see here where every second went.", UiTheme.Strong, ui.Title);
            ui.Space(8);
            ui.Paragraph("Normal laps, slow laps, the pit lane, the laps into and out of the pits: line by line against the winner of your class, to the tenth.");
        }
    }

    private void DrawRace(Ui ui, IAppModel app, IPastRaces memory, SessionRecord race)
    {
        var bill = race.Bills.FirstOrDefault(one => KeyOf(one) == _against) ?? (race.Bills is [var usual, ..] ? usual : null);
        DrawResult(ui, race);
        if (bill is not null) DrawBill(ui, memory, race, bill);
        if (_words.Has(app, race))
            using (ui.Card("Your engineer about this race")) _words.Draw(ui, app, race);
        var cards = new List<Action>(4);
        if (bill is not null && BillWords.OnTheLap(bill) is { Length: > 0 } where) cards.Add(() => DrawLap(ui, app, race, bill, where));
        if (race.Marks.Count > 0) cards.Add(() => DrawMoments(ui, race, memory.IsRecorded(race)));
        if (race.Smoothness is { } smooth) cards.Add(() => DrawSmoothness(ui, smooth));
        if (race.Calls.Count > 0) cards.Add(() => DrawCalls(ui, race.Calls));
        ui.Cards(cards);
        var line = ui.Take(ui.Px(36));
        ui.LinkAt(line.X, line.Y, line.Height, "Who was there, and all your other races", out var others);
        if (others) ui.GoTo = "Races";
    }

    // ---- the result ----

    private static void DrawResult(Ui ui, SessionRecord race)
    {
        using var card = ui.Card();
        var sentences = race.Bills is [var bill, ..] ? BillWords.Headline(race, bill) : WithoutBill(race);
        var left = ui.Px(116);
        var columns = ui.Split(left, Math.Max(1, ui.Width - ui.Px(16) - left));
        using (columns.Next())
        {
            var large = ui.Fonts.Get(BuiltInFonts.Family, 600, ui.Px(60));
            ui.List.Text(ui.Take(ui.Px(62)), race.ClassPlace > 0 ? $"P{race.ClassPlace}" : Format.Missing, large, UiTheme.Strong);
            ui.Paragraph(race.ClassPlace > 0 ? $"of {race.CarsInClass} in {(race.Class.Length > 0 ? race.Class : "class")}" : "no place known", UiTheme.Soft);
        }
        using (columns.Next())
        {
            ui.Space(6);
            ui.Paragraph(sentences[0], UiTheme.Strong, ui.Title);
            if (sentences.Length > 1) ui.Paragraph(string.Join(' ', sentences.Skip(1)), UiTheme.Text, ui.Heading);
            ui.Space(6);
            ui.Paragraph(InLines(ui, Facts(race)), UiTheme.Soft);
        }
        columns.Done();
    }

    private static string[] WithoutBill(SessionRecord race)
    {
        var early = BillWords.EndedEarly(race);
        if (race.CarsInClass < 2) return [early.Length > 0 ? early : "You were alone in your class."];
        return [early.Length > 0 ? early : "The app has seen too little of this race.", "It takes a few whole laps to say where the time went."];
    }

    private static string[] Facts(SessionRecord race)
    {
        Span<char> buffer = stackalloc char[16];
        return
        [
            race.Track, race.Car, When(race.At), race.StartedFrom > 0 ? $"started {race.StartedFrom}{Ordinal(race.StartedFrom)}" : "", Format.Count(race.Laps, "lap"), race.BestLap > 0 ? $"best {Format.LapTime(buffer, race.BestLap)}" : "",
            race.Stops >= 0 ? Format.Count(race.Stops, "stop") : "", race.Incidents >= 0 ? Format.Count(race.Incidents, "incident point") : "",
        ];
    }

    /// <summary>One after the other. A line ends between two of them, never inside of one.</summary>
    private static string InLines(Ui ui, IEnumerable<string> facts)
    {
        var (before, line) = ("", "");
        foreach (var fact in facts.Where(fact => fact.Length > 0))
        {
            var longer = line.Length == 0 ? fact : $"{line}  \u00B7  {fact}";
            if (line.Length > 0 && ui.Body.Measure(longer) > ui.Width) (before, line) = ($"{before}{line}\n", fact);
            else line = longer;
        }
        return before + line;
    }

    // ---- the bill ----

    private void DrawBill(Ui ui, IPastRaces memory, SessionRecord race, RaceBill bill)
    {
        var top = ui.Rest;
        using var card = ui.Card("Where the time went");
        var against = new Box(top.Right - ui.Px(16 + 300), top.Y + ui.Px(12), ui.Px(300), ui.Px(32));
        var other = KeyOf(bill);
        if (race.Bills.Count < 2) ui.List.Text(against with { X = against.X - ui.Px(60), Width = against.Width + ui.Px(60) }, $"against {NameOf(bill)}", ui.Body, UiTheme.Soft, TextAlign.Right);
        else
        {
            ui.List.Text(against with { X = against.X - ui.Px(70), Width = ui.Px(60) }, "against", ui.Body, UiTheme.Soft, TextAlign.Right);
            if (ui.ChoiceAt(against, "Against", ref other, [.. race.Bills.Select(one => (KeyOf(one), NameOf(one)))])) _against = other;
        }
        ui.Space(12);
        var chart = ui.Take(BillChart.HeightOf(bill, ui.Scale));
        BillChart.Draw(ui.List, chart, bill, new BillFonts(ui.BodyBold, ui.Small, ui.BodyBold, ui.Heading), ui.Scale);
        foreach (var line in BillChart.Exact(bill)) ui.Describe(ui.Id(BillWords.Title(line.Part)), UiRole.Text, $"{BillWords.Title(line.Part)}, {BillChart.Signed(line.Seconds)}. {BillWords.Detail(line)}", chart, focusable: false);
        ui.Describe(ui.Id("sum"), UiRole.Text, $"Together {BillChart.Signed(bill.Gap)}", chart, focusable: false);
        foreach (var line in bill.Lines.Where(line => line.IsEstimate))
            if (BillWords.Estimate(race, bill, line) is { Length: > 0 } words) ui.Paragraph($"~ {words}");
        if (BillWords.Reach(bill, race.Laps) is { Length: > 0 } reach)
        {
            ui.Space(4);
            ui.Paragraph(reach, UiTheme.Soft, ui.Small);
        }
        ui.Space(10);
        switch (ui.Buttons(("Copy as a picture", ButtonLook.Normal), ("Save the picture", ButtonLook.Normal)))
        {
            case 0:
                // First, because the window says it when another program holds the clipboard.
                ui.Toast("Copied. No names of others are on it.");
                using (var picture = ReviewPicture.Draw(race, bill, ui.Fonts)) ui.Host.WriteClipboard(picture);
                break;
            case 1 when _saving != Saving.Running:
                _saving = Saving.Running;
                memory.SavePicture($"{race.Id}_race-bill{(bill.Place > 0 ? $"-P{bill.Place}" : "")}", ReviewPicture.Draw(race, bill, ui.Fonts), worked => _saving = worked ? Saving.Done : Saving.Failed);
                break;
        }
        if (ui.More("How it is counted")) ui.Document(string.Join('\n', BillWords.Rules.Select(rule => $"- {rule}")));
    }

    private void TellAboutPicture(Ui ui, IPastRaces memory)
    {
        if (_saving == Saving.Done) ui.Toast("The picture is saved. No names of others are on it.", "Open the folder", () => ui.Host.OpenLink(memory.Reports));
        else if (_saving == Saving.Failed) ui.Toast("The picture could not be saved. Is the disk full?");
        else return;
        _saving = Saving.None;
    }

    private static (string, string) KeyOf(RaceBill bill) => (bill.Number, bill.Name);

    /// <summary>"P1  #10  Bernhard Keller".</summary>
    private static string NameOf(RaceBill bill) => string.Join("  ", new[] { bill.Place > 0 ? $"P{bill.Place}" : "", bill.Number.Length > 0 ? $"#{bill.Number}" : "", bill.Name }.Where(part => part.Length > 0));

    // ---- the lap ----

    /// <summary>Twenty pieces of the lap from left to right: up = lost, down = won.</summary>
    private static void DrawLap(Ui ui, IAppModel app, SessionRecord race, RaceBill bill, string where)
    {
        using var card = ui.Card("Where on the lap");
        ui.Paragraph(where);
        ui.Space(8);
        // It takes a tenth of a second to fill the height: a few hundredths must not look like a disaster.
        const float tenth = 0.1f;
        var (up, down) = (Math.Max(0, bill.Sections.Max()), Math.Max(0, -bill.Sections.Min()));
        var perSecond = ui.Px(96) / Math.Max(tenth, up + down);
        var box = ui.Take((int)MathF.Ceiling((up + down) * perSecond) + ui.Px(2));
        var zero = box.Y + (int)MathF.Ceiling(up * perSecond);
        for (var i = 0; i < bill.Sections.Count; i++)
        {
            var (from, until) = (box.X + (box.Width * i / bill.Sections.Count), box.X + (box.Width * (i + 1) / bill.Sections.Count));
            var height = (int)MathF.Round(bill.Sections[i] * perSecond);
            var column = height >= 0 ? new Box(from, zero - height, until - from, height) : new Box(from, zero, until - from, -height);
            ui.List.Fill(column.Inset(ui.Px(2), 0), height >= 0 ? UiTheme.Bad : UiTheme.Accent, ui.Px(2));
        }
        ui.List.Fill(new Box(box.X, zero, box.Width, Math.Max(1, ui.Px(1))), UiTheme.InputBorder);
        DrawPlaces(ui, bill, ui.Take(ui.Px(22)));
        // if (bill.Places is [var worst, ..]) TargetPage.DrawWayToName(ui, app, race.Track, worst.Fraction);  // 261226-174142 CLA
        if (bill.Places is [var worst, ..]) LapCards.DrawWayToName(ui, app, race.Track, worst.Fraction);  // 261226-174142 CLA
    }

    /// <summary>Under the worst columns what people call these places, and the ends of the lap where there is room.</summary>
    private static void DrawPlaces(Ui ui, RaceBill bill, Box line)
    {
        var taken = new List<(int From, int Until)>(4);
        foreach (var place in bill.Places) Write(SessionNumbers.WordsFor(place) ?? $"{place.Fraction * 100:F0} %", place.Fraction, UiTheme.Text);
        Write("start", 0, UiTheme.Soft);
        Write("finish", 1, UiTheme.Soft);

        void Write(string words, float at, Rgba ink)
        {
            var (width, gap) = ((int)ui.Small.Measure(words) + 2, ui.Px(12));
            var from = Math.Clamp(line.X + (int)(line.Width * at) - (width / 2), line.X, line.Right - width);
            if (taken.Exists(other => from < other.Until + gap && other.From < from + width + gap)) return;
            taken.Add((from, from + width));
            ui.List.Text(new Box(from, line.Y, width, line.Height), words, ui.Small, ink);
        }
    }

    // ---- the moments ----

    /// <summary>When they were on the clock that a replay shows too: he finds them there himself.</summary>
    private static void DrawMoments(Ui ui, SessionRecord race, bool isRecorded)
    {
        using var card = ui.Card("Moments you marked");
        Span<char> buffer = stackalloc char[16];
        foreach (var mark in race.Marks)
            OnLap(ui, mark.Lap, $"Session time {Format.Clock(buffer, mark.SessionTime)}{(SessionNumbers.WordsFor(mark.Place) is { } place ? $", {place}" : "")}", UiTheme.Text);
        if (race.Sim != Sim.IRacing || !isRecorded) return;
        ui.Space(4);
        // ui.Paragraph("Go to this time in iRacing's replay: the overlays then show your pedals, fuel and gaps of that moment, and you can ask the engineer about it.", UiTheme.Soft, ui.Small);  // 261226-153942 CLA
        ui.Paragraph("Go to this time in iRacing's replay and ask the engineer about it: he knows your pedals, fuel and gaps of that moment.", UiTheme.Soft, ui.Small);  // 261226-153942 CLA
    }

    // ---- the engineer ----

    private static void DrawCalls(Ui ui, IReadOnlyList<CallNote> calls)
    {
        using var card = ui.Card("Your engineer");
        ui.Paragraph(CallNote.Sum(calls));
        if (!ui.More("All of them")) return;
        foreach (var call in calls)
        {
            var said = call.HeldBack.Length == 0;
            var row = OnLap(ui, call.Lap, call.Words, said ? UiTheme.Text : UiTheme.Soft, !said ? $"Held back: {call.HeldBack}" : call.Right == false ? call.Off : "");
            if (call.Right is not { } right || row.Intersect(ui.List.Clip).IsEmpty) continue;
            var mark = new Box(row.Right - ui.Px(18), row.Y + ui.Px(2), ui.Px(16), ui.Px(16));
            ui.List.Shape(mark, right ? Shapes.Check : Shapes.Cross, right ? UiTheme.Good : UiTheme.Bad);
            ui.Describe(ui.Id($"{call.Lap} {call.Words}"), UiRole.Text, right ? "was right" : "was wrong", mark, focusable: false);
        }
    }

    /// <summary>One line of a list that goes by laps. A long text makes it higher. A day of racing has hundreds: only those in sight are drawn.</summary>
    private static Box OnLap(Ui ui, int lap, string text, Rgba ink, string note = "")
    {
        var left = ui.Px(66);
        var width = ui.Width - left - ui.Px(28);
        var row = ui.Take((ui.CountLines(text, ui.Body, width) * ui.Px(21)) + (note.Length > 0 ? ui.CountLines(note, ui.Small, width) * ui.Px(18) : 0) + ui.Px(8));
        if (row.Intersect(ui.List.Clip).IsEmpty) return row;
        using (ui.Column(row with { Width = left })) ui.Paragraph($"Lap {lap}", UiTheme.Soft);
        using (ui.Column(new Box(row.X + left, row.Y, width, row.Height)))
        {
            ui.Paragraph(text, ink);
            if (note.Length > 0) ui.Paragraph(note, UiTheme.Soft, ui.Small);
        }
        return row;
    }

    // ---- smoothness ----

    private static void DrawSmoothness(Ui ui, SmoothnessReport smooth)
    {
        using var card = ui.Card("Did the game run smoothly?");
        ui.Paragraph(smooth.Line);
        ui.Space(4);
        ui.Paragraph($"Watched for {Format.Count((int)MathF.Round(smooth.Minutes), "minute")} on the track. What went on at the same time is not always the reason, and very short hitches stay unseen.", UiTheme.Soft, ui.Small);
        if (smooth.Hitches.Count == 0 || !ui.More("Every one of them")) return;
        foreach (var hitch in smooth.Hitches) OnLap(ui, hitch.Lap, $"{Format.Capital(hitch.Detail)}.", UiTheme.Text);
    }

    // ---- words ----

    /// <summary>"today 20:14", "yesterday 9:30", "3 Dec 18:00".</summary>
    internal static string When(DateTimeOffset at)
    {
        var days = (DateTime.Now.Date - at.LocalDateTime.Date).Days;
        return days switch { 0 => $"today {at.LocalDateTime:HH:mm}", 1 => $"yesterday {at.LocalDateTime:HH:mm}", _ => at.LocalDateTime.ToString(at.LocalDateTime.Year == DateTime.Now.Year ? "d MMM HH:mm" : "d MMM yyyy") };
    }

    private static string Ordinal(int number) => (number % 100) is >= 11 and <= 13 ? "th" : (number % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
}
