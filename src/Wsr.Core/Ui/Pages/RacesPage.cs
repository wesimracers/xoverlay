using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>What this page needs from the app's memory. Nothing here waits for the disk: what is not there yet comes a moment later.</summary>
public interface IPastRaces
{
    /// <summary>Newest first, without the people. Whoever asks first starts the reading.</summary>
    IReadOnlyList<SessionRecord> Sessions { get; }

    /// <summary>False while more of them are being read.</summary>
    bool IsComplete { get; }

    /// <summary>The whole record, null until it has been read.</summary>
    SessionRecord? Open(string id);

    /// <summary>What the engineer has written about it, empty when he has not. Null until it has been read.</summary>
    string? SummaryOf(SessionRecord session);

    /// <summary>Who is there right now, null without a game.</summary>
    SessionRecord? Running { get; }

    /// <summary>There is a recording of it that can be copied.</summary>
    bool IsRecorded(SessionRecord session);

    /// <summary>Copies it without names into the folder of the problem reports, and tells on another thread whether it worked.</summary>
    void CopyForOthers(SessionRecord session, Action<bool> done);

    /// <summary>Saves a picture there and throws it away. The name is without an ending.</summary>
    void SavePicture(string name, Surface picture, Action<bool> done);

    void Erase(SessionRecord session);

    void EraseAll();

    DriverMarks Marks { get; }

    KnowledgeStore Knowledge { get; }

    RecorderStatus Recording { get; }

    /// <summary>Bytes of all recordings.</summary>
    long Recorded { get; }

    /// <summary>The folders of the recordings and of the problem reports.</summary>
    string Recordings { get; }

    string Reports { get; }

    /// <summary>That folder comes with the first of them.</summary>
    bool HasReports { get; }
}

/// <summary>Past sessions and who was there, the driver's marks on other people, and everything that can be erased.</summary>
public sealed class RacesPage : Page
{
    private const string Now = "now";
    private const int RowsAtOnce = 7, PeopleAtOnce = 10;
    private string _chosen = "", _sure = "", _number = "", _track = "", _car = "";
    private bool _races = true, _everybody, _allMarks, _waiting;
    private volatile Copy _copy;
    private readonly SessionWords _words = new();

    private enum Copy : byte { None, Running, Ready, Failed }

    public override string Title => "Races";
    public override string Family => "Race";
    public override string TabName => "All races";
    public override int Icon => Shapes.Trophy;
    public override double RefreshEvery => _waiting || _words.Waits || _copy == Copy.Running ? 0.2 : 2;

    public override void Draw(Ui ui, IAppModel app)
    {
        var memory = app.Service<IPastRaces>();
        _waiting = false;
        _words.Begin();
        // ui.PageTitle("Races", "Every session you drove, and who was there. The files stay on this PC. An AI only gets the numbers it needs for a summary or a question.");  // 261226-121615 CLA
        ui.PageTitle("Races", "Every session you drove, and who was there. The files stay on this PC, and in your backup when you have one. An AI only gets the numbers it needs for a summary or a question.");  // 261226-121615 CLA
        foreach (var problem in (string[])[memory.Recording.Problem, memory.Marks.Problem])
            if (problem.Length > 0) ui.Notice(problem, UiTheme.Warn, Shapes.Warning);
        if (!app.Settings.Recording.On) ui.Notice("The data of your races is not kept now. Only moments you mark and recordings you start by hand stay here. You can change that under General.", UiTheme.Soft, Shapes.Info);
        TellAboutCopy(ui, memory);
        if (ui.Filter.Length == 0)
        {
            DrawSessions(ui, memory);
            DrawChosen(ui, app, memory);
        }
        DrawMarks(ui, memory.Marks);
        DrawDisk(ui, app, memory);
    }

    // ---- sessions ----

    private void DrawSessions(Ui ui, IPastRaces memory)
    {
        using var card = ui.Card();
        ui.Segments("Your sessions", ref _races, [(true, "Races"), (false, "All")]);
        List<SessionRecord> shown = [.. memory.Sessions.Where(session => !_races || session.Kind == SessionKind.Race)];
        if (memory.Running is { } running) shown.Insert(0, running);
        // What was erased is still in the list for a moment, until the disk has done it.
        if (_chosen != Now && !memory.Sessions.Any(session => session.Id == _chosen)) _chosen = "";
        if (_chosen.Length == 0 && shown.Count > 0) _chosen = IdOf(shown[0]);
        _waiting = !memory.IsComplete;
        // In the smallest window there is just enough room for "Circuit de Spa-Francorchamps" and "out on lap 112". Only a long car ends with dots there.
        ReadOnlySpan<ListColumn> columns = [new("When", 102), new("Track", 203), new("Car", 149), new(_races ? "Result" : "Session", 108, TextAlign.Right)];
        using var scroll = ui.Scroll("sessions", ui.Take(ui.Px(32) + (shown.Count == 0 ? ui.Px(44) : Math.Min(shown.Count, RowsAtOnce) * ui.Px(32))));
        var clicked = ui.Table("sessions", columns, shown.Count, shown.FindIndex(session => IdOf(session) == _chosen), (row, column) => column switch
        {
            0 => (IdOf(shown[row]) == Now ? "Now" : shown[row].At.ToString(shown[row].At.Year == DateTime.Now.Year ? "d MMM, HH:mm" : "d MMM yyyy"), UiTheme.Text),
            1 => (shown[row].Track, UiTheme.Strong),
            2 => (shown[row].Car, UiTheme.Text),
            _ => (IdOf(shown[row]) == Now ? "" : ResultOf(shown[row]), UiTheme.Strong),
        }, _waiting ? "One moment." : _races ? "No race yet. After your first one it stands here, with everybody who was there." : "Nothing yet. After your first session it stands here.");
        if (clicked < 0) return;
        (_chosen, _sure, _everybody) = (IdOf(shown[clicked]), "", false);
        ui.Changed();
    }

    private void DrawChosen(Ui ui, IAppModel app, IPastRaces memory)
    {
        if (_chosen.Length == 0) return;
        var session = _chosen == Now ? memory.Running : memory.Open(_chosen);
        if (session is null)
        {
            if (_chosen == Now) _chosen = "";
            else _waiting = true;
            return;
        }
        using var card = ui.Card(_chosen == Now ? $"{session.Track}, now" : $"{session.Track}, {session.At:d MMMM yyyy}");
        if (_chosen != Now) DrawFacts(ui, session, new Units(app.Settings.Look.MetricUnits, app.Settings.Look.Celsius));
        if (session.Bills.Count > 0)
        {
            var line = ui.Take(ui.Px(28));
            ui.LinkAt(line.X, line.Y, line.Height, "Where the time went", out var asked);
            if (asked) (ui.Kept<AfterRacePage.Wish>().Race, ui.GoTo) = (session.Id, AfterRacePage.Name);
        }
        if (_chosen != Now && _words.Has(app, session))
        {
            ui.Space(8);
            ui.Heading2("Your engineer");
            ui.Space(4);
            _words.Draw(ui, app, session);
            ui.Space(6);
        }
        ui.Space(8);
        ui.Heading2(_chosen == Now ? "Who is there" : "Who was there");
        ui.Paragraph(session.People.Count == 0 ? "Nobody else."
            : $"Switch somebody on to get a ! beside the name in your overlays, next time too. Only you see it.{(session.People[0].NearAt.Count > 0 ? " Who was close when you got incident points comes first." : "")}", UiTheme.Soft, ui.Small);
        ui.Space(4);
        using (ui.OneStop("people"))
            foreach (var person in FirstOf(session.People, _everybody)) DrawPerson(ui, memory.Marks, new DriverMark(session.Sim, person.DriverId, person.Name, "", DateTimeOffset.Now), person);
        ShowAll(ui, session.People.Count, ref _everybody);
        if (_chosen == Now) return;
        ui.Space(10);
        var below = ui.Take(ui.Px(36));
        const string erase = "Erase this session";
        if (_sure != erase && memory.IsRecorded(session))
        {
            var copy = below with { Width = ui.ButtonWidth("Copy without names", -1), Height = ui.Px(34) };
            if (ui.ButtonAt(copy, "Copy without names", enabled: _copy != Copy.Running))
            {
                _copy = Copy.Running;
                memory.CopyForOthers(session, worked => _copy = worked ? Copy.Ready : Copy.Failed);
            }
            below = Box.FromEdges(copy.Right + ui.Px(8), below.Y, below.Right, below.Bottom);
        }
        if (!AskFirst(ui, below, erase, erase, "Its recording goes too. Marked drivers stay marked.")) return;
        memory.Erase(session);
        TellErased(ui);
    }

    private void TellErased(Ui ui)
    {
        _chosen = "";
        ui.Toast("Erased");
        ui.WakeIn(0.2);
    }

    private void TellAboutCopy(Ui ui, IPastRaces memory)
    {
        if (_copy == Copy.Ready) ui.Toast("The copy is ready. Nothing in it tells who drove.", "Open the folder", () => ui.Host.OpenLink(memory.Reports));
        else if (_copy == Copy.Failed) ui.Toast("The copy could not be made. The log says why.");
        else return;
        _copy = Copy.None;
    }

    private static void DrawFacts(Ui ui, SessionRecord session, Units units)
    {
        Span<char> buffer = stackalloc char[16];
        var temperature = float.IsNaN(session.HottestTrack) ? "" : $", {units.Temperature(session.HottestTrack):F0} \u00B0{units.TemperatureUnit}";
        var place = session is { Kind: SessionKind.Race, End: not SessionEnd.Finished } ? "Last seen" : session is { Kind: SessionKind.Race, StartedFrom: > 0 } ? $"Started {session.StartedFrom}" : "Place in class";
        (string Label, string Value, float Share)[] facts =
        [
            (place, session.ClassPlace > 0 ? $"{session.ClassPlace} of {session.CarsInClass}" : Format.Missing, 0.17f),
            ("Laps", session.Laps.ToString(), 0.12f), ("Best lap", Format.LapTime(buffer, session.BestLap).ToString(), 0.17f), ("Stops", session.Stops < 0 ? Format.Missing : session.Stops.ToString(), 0.12f),
            ("Incidents", session.Incidents < 0 ? Format.Missing : $"{session.Incidents}x", 0.14f), ("Track", GroundOf(session) + temperature, 0.28f),
        ];
        var line = ui.Take(ui.Px(62));
        var (labelsAt, valuesAt) = (line.X, line.X);
        foreach (var (label, value, share) in facts)
        {
            Text(ui, line with { Height = ui.Px(20) }, ref labelsAt, share, label, ui.Small, UiTheme.Soft);
            Text(ui, line with { Y = line.Y + ui.Px(20), Height = ui.Px(28) }, ref valuesAt, share, value, ui.Heading, UiTheme.Strong);
        }
        if (session.Marks.Count > 0)
            ui.Paragraph($"You marked {Format.Count(session.Marks.Count, "moment")}: {string.Join(", ", session.Marks.Select(mark => $"lap {mark.Lap}{(SessionNumbers.WordsFor(mark.Place) is { } place ? $" ({place})" : "")}"))}.");
    }

    // ---- people ----

    private static IEnumerable<T> FirstOf<T>(IReadOnlyList<T> people, bool all) => all ? people : people.Take(PeopleAtOnce);

    private static void ShowAll(Ui ui, int count, ref bool all)
    {
        if (all || count <= PeopleAtOnce || !ui.Button($"Show all {count}", ButtonLook.Quiet, Shapes.ChevronDown)) return;
        all = true;
        ui.Changed();
    }

    /// <summary>One line: who, where he was, and the switch. A marked one has room for a note.</summary>
    private static void DrawPerson(Ui ui, DriverMarks marks, DriverMark mark, Person person)
    {
        var line = ui.Take(ui.Px(38));
        var toggle = new Box(line.Right - ui.Px(44), line.Y, ui.Px(44), line.Height);
        using var names = ui.Scope($"{person.Number} {person.DriverId} {person.Name}");
        if (!line.Overlaps(ui.List.Clip))
        {
            // The keyboard can go there, but nobody sees it now.
            ui.Interact(ui.Id("mark"), toggle);
            return;
        }
        var known = marks.Of(mark.Sim, mark.DriverId, mark.Name);
        var at = line.X;
        if (person.Number.Length > 0) Text(ui, line, ref at, 0.07f, "#" + person.Number, ui.Body, UiTheme.Soft);
        Text(ui, line, ref at, 0.27f, person.Name.Length > 0 ? person.Name : $"Number {person.DriverId}", ui.BodyBold, known is null ? UiTheme.Strong : UiTheme.Warn);
        Text(ui, line, ref at, 0.15f, person.Place > 0 ? $"{person.Class} P{person.Place}" : person.Class, ui.Body, UiTheme.Text);
        if (person.NearAt.Count > 0) Text(ui, line, ref at, 0.17f, $"close, lap {string.Join(", ", person.NearAt)}", ui.Small, UiTheme.Warn);
        var on = known is not null;
        // First the switch: whoever has just used it with the keyboard comes to the note next.
        var switched = ui.ToggleAt(toggle, "mark", ref on);
        if (known is not null)
        {
            var note = known.Note;
            if (ui.TextBoxAt(Box.FromEdges(at, line.Y + ui.Px(4), toggle.X - ui.Px(12), line.Bottom - ui.Px(4)), "note", ref note, "Note, only for you", most: 120)) marks.Set(known with { Note = note.Trim() });
        }
        if (!switched) return;
        if (on) marks.Set(mark);
        else if (known is not null)
        {
            marks.Remove(known);
            ui.Toast($"{(known.Name.Length > 0 ? known.Name : "The driver")} is no longer marked", "Undo", () => marks.Set(known));
        }
    }

    private static void Text(Ui ui, Box line, ref int at, float share, string text, SizedFont font, Rgba color)
    {
        var width = (int)(line.Width * share);
        ui.List.Text(new Box(at, line.Y, width - ui.Px(8), line.Height), text, font, color);
        at += width;
    }

    private void DrawMarks(Ui ui, DriverMarks marks)
    {
        using var card = ui.Card("Marked drivers");
        if (ui.Filter.Length == 0)
        {
            if (marks.All.Count == 0) ui.Paragraph("Nobody. Open a session above and switch somebody on, or add an iRacing number here.", UiTheme.Soft);
            using (ui.OneStop("marks"))
                foreach (var mark in FirstOf(marks.All, _allMarks)) DrawPerson(ui, marks, mark, new Person(mark.DriverId, mark.Name, "", "", GameOf(mark.Sim), 0, []));
            ShowAll(ui, marks.All.Count, ref _allMarks);
        }
        if (!ui.TextBox("Mark an iRacing number", ref _number, "for example 123456", "The customer number of a driver, as on the profile page.", most: 12) || _number.Length == 0) return;
        if (long.TryParse(_number, out var id) && id > 0)
        {
            if (marks.Of(Sim.IRacing, id, "") is null) marks.Set(new DriverMark(Sim.IRacing, id, "", "", DateTimeOffset.Now));
            _number = "";
        }
        else ui.Toast("That is not a number. An iRacing number has only digits.");
    }

    // ---- disk ----

    private void DrawDisk(Ui ui, IAppModel app, IPastRaces memory)
    {
        using var card = ui.Card("On this PC");
        var (used, most) = (memory.Recorded / 1048576f, Math.Max(1f, app.Settings.Recording.MaxTotalMb));
        ui.Meter("Recordings", used / most, $"{used / 1000:F1} of {most / 1000:F1} GB", UiTheme.Accent);
        if (ui.Filter.Length == 0)
        {
            var line = ui.Take(ui.Px(40));
            var width = ui.ButtonWidth("Open the recordings", Shapes.Folder);
            if (ui.ButtonAt(new Box(line.X, line.Y + ui.Px(3), width, ui.Px(34)), "Open the recordings", icon: Shapes.Folder, enabled: memory.Recorded > 0)) ui.Host.OpenLink(memory.Recordings);
            if (ui.ButtonAt(new Box(line.X + width + ui.Px(8), line.Y + ui.Px(3), ui.ButtonWidth("Open problem reports", Shapes.Folder), ui.Px(34)), "Open problem reports", icon: Shapes.Folder, enabled: memory.HasReports)) ui.Host.OpenLink(memory.Reports);
            ui.Space(6);
            ui.Paragraph("Recordings hold the names of everybody who drove: keep them to yourself. Problem reports hold none and can be sent to others.", UiTheme.Soft, ui.Small);
            ui.Space(6);
            ui.Divider();
            ui.Space(6);
        }
        if (memory.Sessions.Count > 0 && AskRow(ui, "Erase all sessions", "Every entry above with its recording and its numbers. Marked drivers stay marked."))
        {
            memory.EraseAll();
            TellErased(ui);
        }
        if (ui.Filter.Length == 0 && memory.Sessions.Count > 0)
        {
            ui.Space(6);
            ui.Divider();
            ui.Space(6);
        }
        DrawLearned(ui, app, memory);
    }

    private void DrawLearned(Ui ui, IAppModel app, IPastRaces memory)
    {
        var places = memory.Knowledge.Places;
        var names = NamesOf(memory.Sessions);
        if (ui.Filter.Length == 0)
        {
            // Old telemetry also tells about tracks that no session here has a name for. Cars are not counted: some things are kept for a whole class.
            var learned = places.Where(place => place.Track != KnowledgeStore.AnyTrack).ToList();
            ui.Paragraph(learned.Count == 0 ? "The app does not know any track yet. It learns pace, fuel use, tyre wear, corners and your habits while you drive."
                : $"The app has learned {Format.Count(learned.Sum(place => place.Files), "thing")} about {Format.Count(learned.DistinctBy(place => place.Track).Count(), "track")}. It learns pace, fuel use, tyre wear, corners and your habits.", UiTheme.Text);
            if (memory.Knowledge.LeftAlone is > 0 and var bad) ui.Paragraph(bad == 1 ? "1 file could not be read. It is left alone until you erase it here." : $"{bad} files could not be read. They are left alone until you erase them here.", UiTheme.Warn);
        }
        if (places.Count == 0) return;
        ui.Choice("Forget which track", ref _track, Choices("All tracks", places.Select(place => place.Track)));
        ui.Choice("Forget which car", ref _car, Choices("All cars", places.Select(place => place.Car)));
        var what = (_track, _car) switch { ("", "") => "everything that was learned", (_, "") => $"what was learned about {names[_track]}", ("", _) => $"what was learned about the {names[_car]}", _ => $"what was learned about the {names[_car]} at {names[_track]}" };
        // Words belong to no track, and names for corners to no car.
        var own = (_track, _car) switch { ("", "") => "Your own words for the car and your names for corners go with it, and what the app learns in the running session.", (_, "") => "Your names for its corners go with it, and what the app learns in the running session.", _ => "What the app learns in the running session is lost too." };
        if (!AskRow(ui, $"Erase {what}", $"{own} Recordings and past sessions stay.")) return;
        memory.Knowledge.Erase(track: _track, car: _car);
        app.Service<TargetWatch>().Forget();
        (_track, _car) = ("", "");
        ui.Toast("Erased");

        List<(string, string)> Choices(string all, IEnumerable<string> folders) =>
            [("", all), .. folders.Distinct().Where(names.ContainsKey).OrderBy(folder => names[folder], StringComparer.OrdinalIgnoreCase).Select(folder => (folder, names[folder]))];
    }

    /// <summary>The learned files know tracks and cars only by the names of their folders; the past sessions know what people call them.</summary>
    private static Dictionary<string, string> NamesOf(IReadOnlyList<SessionRecord> sessions)
    {
        var names = new Dictionary<string, string>();
        foreach (var session in sessions.DistinctBy(session => session.TrackKey)) names.TryAdd(FileName.Unique(session.TrackKey), session.Track);
        foreach (var session in sessions.DistinctBy(session => session.CarPath)) names.TryAdd(FileName.Unique(session.CarPath), session.Car);
        return names;
    }

    private bool AskRow(Ui ui, string title, string help)
    {
        if (!ui.Row(title, help, 260, out var place)) return false;
        // At the right end like all buttons of a row. A second click in the same place then hits "Keep".
        var width = _sure == title ? ui.ButtonWidth("Erase for good", -1) + ui.Px(8) + ui.ButtonWidth("Keep", -1) : ui.ButtonWidth("Erase", -1);
        return AskFirst(ui, new Box(Math.Max(place.X, place.Right - width), place.Y + ((place.Height - ui.Px(34)) / 2), width, place.Height), title, "Erase", "");
    }

    /// <summary>A button that asks once more before something is lost. True when the driver is sure.</summary>
    private bool AskFirst(Ui ui, Box line, string what, string text, string warning)
    {
        using var names = ui.Scope(what);
        var box = new Box(line.X, line.Y, ui.ButtonWidth(text, -1), ui.Px(34));
        if (_sure != what)
        {
            if (!ui.ButtonAt(box, text)) return false;
            _sure = what;
            ui.Changed();
            return false;
        }
        var yes = box with { Width = ui.ButtonWidth("Erase for good", -1) };
        var no = new Box(yes.Right + ui.Px(8), box.Y, ui.ButtonWidth("Keep", -1), box.Height);
        if (warning.Length > 0) ui.List.Text(Box.FromEdges(no.Right + ui.Px(14), box.Y, line.Right, box.Bottom), warning, ui.Body, UiTheme.Text);
        var erase = ui.ButtonAt(yes, "Erase for good", ButtonLook.Danger);
        if (!erase && !ui.ButtonAt(no, "Keep")) return false;
        _sure = "";
        ui.Changed();
        return erase;
    }

    // ---- words ----

    private static string IdOf(SessionRecord session) => session.Id.Length == 0 ? Now : session.Id;

    private static string GameOf(Sim sim) => sim switch { Sim.IRacing => "iRacing", Sim.LeMansUltimate => "LMU", Sim.RFactor2 => "rFactor 2", _ => "" };

    /// <summary>What came out of a race. One that we did not see to its end has no result: the driver may have left it, or only the app. Of any other session: what it was.</summary>
    private static string ResultOf(SessionRecord session) => session switch
    {
        { Kind: SessionKind.Unknown } => "Session",
        { Kind: not SessionKind.Race } => session.Kind.Name(),
        { End: SessionEnd.Disqualified } => "disqualified",
        { End: SessionEnd.Retired } => $"out on lap {session.Laps + 1}",
        { End: SessionEnd.Left } => $"until lap {session.Laps + 1}",
        { ClassPlace: > 0 } => $"{session.ClassPlace} of {session.CarsInClass}",
        _ => Format.Count(session.Laps, "lap"),
    };

    private static string GroundOf(SessionRecord session) => session switch { { Wettest: 0 } => "", { Wettest: <= 2 } => "Dry", { Driest: >= 3 } => "Wet", _ => "Wet and dry" };
}
