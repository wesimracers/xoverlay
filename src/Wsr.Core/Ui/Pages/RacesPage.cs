using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Recording;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>What this page needs from the app's memory. Nothing here waits for the disk: what is not there yet comes a moment later.</summary>
public interface IPastRaces
{
    /// <summary>Newest first, without the people.</summary>
    IReadOnlyList<SessionRecord> Sessions { get; }

    /// <summary>The whole record, null until it has been read.</summary>
    SessionRecord? Open(string id);

    /// <summary>Who is there right now, null without a game.</summary>
    SessionRecord? Running { get; }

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
}

/// <summary>Past sessions and who was there, the driver's marks on other people, and everything that can be erased.</summary>
public sealed class RacesPage : Page
{
    private const string Now = "now";
    private const int RowsAtOnce = 7, PeopleAtOnce = 10;
    private string _chosen = "", _sure = "", _number = "", _track = "", _car = "";
    private bool _races = true, _everybody, _waiting;

    public override string Title => "Races";
    public override int Icon => Shapes.Trophy;
    public override double RefreshEvery => _waiting ? 0.2 : 2;

    public override void Draw(Ui ui, IAppModel app)
    {
        var memory = app.Service<IPastRaces>();
        _waiting = false;
        ui.PageTitle("Races", "Every session you drove, and who was there. All of it stays on this PC.");
        foreach (var problem in (string[])[memory.Recording.Problem, memory.Marks.Problem])
            if (problem.Length > 0) ui.Notice(problem, UiTheme.Warn, Shapes.Warning);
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
        if (_chosen.Length == 0 && shown.Count > 0) _chosen = IdOf(shown[0]);
        ReadOnlySpan<ListColumn> columns = [new("When", 2.2f), new("Track", 3.4f), new("Car", 3.2f), new(_races ? "" : "Session", _races ? 0.1f : 1.4f), new("Result", 2, TextAlign.Right)];
        using var scroll = ui.Scroll("sessions", ui.Take(ui.Px(32) + (shown.Count == 0 ? ui.Px(44) : Math.Min(shown.Count, RowsAtOnce) * ui.Px(32))));
        var clicked = ui.Table("sessions", columns, shown.Count, shown.FindIndex(session => IdOf(session) == _chosen), (row, column) => column switch
        {
            0 => (IdOf(shown[row]) == Now ? "Now" : shown[row].At.ToString(shown[row].At.Year == DateTime.Now.Year ? "d MMM, HH:mm" : "d MMM yyyy"), UiTheme.Text),
            1 => (shown[row].Track, UiTheme.Strong),
            2 => (shown[row].Car, UiTheme.Text),
            3 => (_races ? "" : KindOf(shown[row].Kind), UiTheme.Soft),
            _ => (IdOf(shown[row]) == Now ? "" : ResultOf(shown[row]), UiTheme.Strong),
        }, _races ? "No race yet. After your first one it stands here, with everybody who was there." : "Nothing yet. After your first session it stands here.");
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
            _waiting = _chosen != Now;
            if (_chosen == Now) _chosen = "";
            return;
        }
        using var card = ui.Card(_chosen == Now ? $"{session.Track}, now" : $"{session.Track}, {session.At:d MMMM yyyy}");
        if (_chosen != Now) DrawFacts(ui, session, new Units(app.Settings.Look.MetricUnits, app.Settings.Look.Celsius));
        ui.Space(8);
        ui.Heading2(_chosen == Now ? "Who is there" : "Who was there");
        ui.Paragraph(session.People.Count == 0 ? "Nobody else."
            : $"Switch somebody on to get a ! beside the name in your overlays, next time too. Only you see it.{(session.People[0].NearAt.Count > 0 ? " Who was close when you got incident points comes first." : "")}", UiTheme.Soft, ui.Small);
        ui.Space(4);
        foreach (var person in _everybody ? session.People : session.People.Take(PeopleAtOnce)) DrawPerson(ui, memory.Marks, new DriverMark(session.Sim, person.DriverId, person.Name, "", DateTimeOffset.Now), person);
        if (!_everybody && session.People.Count > PeopleAtOnce && ui.Button($"Show all {session.People.Count}", ButtonLook.Quiet, Shapes.ChevronDown))
        {
            _everybody = true;
            ui.Changed();
        }
        if (_chosen == Now) return;
        ui.Space(10);
        if (!AskFirst(ui, ui.Take(ui.Px(36)), "Erase this session", "Erase this session", "Its recording goes too. Marked drivers stay marked.")) return;
        memory.Erase(session);
        _chosen = "";
        ui.Toast("Erased");
    }

    private static void DrawFacts(Ui ui, SessionRecord session, Units units)
    {
        Span<char> buffer = stackalloc char[16];
        var temperature = float.IsNaN(session.HottestTrack) ? "" : $", {units.Temperature(session.HottestTrack):F0} \u00B0{units.TemperatureUnit}";
        (string Label, string Value)[] facts =
        [
            (session.Kind == SessionKind.Race && session.StartedFrom > 0 ? $"Started {session.StartedFrom}" : "Place in class", session.ClassPlace > 0 ? $"{session.ClassPlace} of {session.CarsInClass}" : Format.Missing),
            ("Laps", session.Laps.ToString()), ("Best lap", Format.LapTime(buffer, session.BestLap).ToString()), ("Stops", session.Stops.ToString()),
            ("Incidents", session.Incidents < 0 ? Format.Missing : $"{session.Incidents}x"), ("Track", GroundOf(session) + temperature),
        ];
        var line = ui.Take(ui.Px(62));
        for (var i = 0; i < facts.Length; i++)
        {
            var box = new Box(line.X + (line.Width * i / facts.Length), line.Y, (line.Width / facts.Length) - ui.Px(8), line.Height);
            ui.List.Text(box with { Height = ui.Px(20) }, facts[i].Label, ui.Small, UiTheme.Soft);
            ui.List.Text(new Box(box.X, box.Y + ui.Px(20), box.Width, ui.Px(28)), facts[i].Value, ui.Heading, UiTheme.Strong);
        }
        if (session.Marks.Count > 0)
            ui.Paragraph($"You marked {(session.Marks.Count == 1 ? "a moment" : $"{session.Marks.Count} moments")}: {string.Join(", ", session.Marks.Select(mark => $"lap {mark.Lap}{(mark.Corner > 0 ? $" in turn {mark.Corner}" : "")}"))}.");
    }

    // ---- people ----

    /// <summary>One line: who, where he was, and the switch. A marked one has room for a note.</summary>
    private static void DrawPerson(Ui ui, DriverMarks marks, DriverMark mark, Person person)
    {
        var line = ui.Take(ui.Px(38));
        if (line.Intersect(ui.List.Clip).IsEmpty) return;
        var known = marks.Of(mark.Sim, mark.DriverId, mark.Name);
        using var names = ui.Scope($"{person.Number} {person.DriverId} {person.Name}");
        var at = line.X;
        Text(ui, line, ref at, 0.07f, person.Number.Length > 0 ? "#" + person.Number : "", ui.Body, UiTheme.Soft);
        Text(ui, line, ref at, 0.27f, person.Name.Length > 0 ? person.Name : $"iRacing number {person.DriverId}", ui.BodyBold, known is null ? UiTheme.Strong : UiTheme.Warn);
        Text(ui, line, ref at, 0.15f, person.Place > 0 ? $"{person.Class} P{person.Place}" : person.Class, ui.Body, UiTheme.Text);
        Text(ui, line, ref at, 0.17f, person.NearAt.Count == 0 ? "" : $"close, lap {string.Join(", ", person.NearAt)}", ui.Small, UiTheme.Warn);
        var on = known is not null;
        var toggle = new Box(line.Right - ui.Px(44), line.Y, ui.Px(44), line.Height);
        if (known is not null)
        {
            var note = known.Note;
            if (ui.TextBoxAt(Box.FromEdges(at, line.Y + ui.Px(4), toggle.X - ui.Px(12), line.Bottom - ui.Px(4)), "note", ref note, "Note, only for you", most: 120)) marks.Set(known with { Note = note.Trim() });
        }
        if (!ui.ToggleAt(toggle, "mark", ref on)) return;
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
            foreach (var mark in marks.All) DrawPerson(ui, marks, mark, new Person(mark.DriverId, mark.Name, "", "", GameOf(mark.Sim), 0, []));
        }
        if (!ui.TextBox("Mark an iRacing number", ref _number, "for example 123456", "The customer number of a driver, as on the profile page.", most: 12) || _number.Length == 0) return;
        if (long.TryParse(_number, out var id) && id > 0)
        {
            marks.Add([new DriverMark(Sim.IRacing, id, "", "", DateTimeOffset.Now)]);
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
            if (ui.ButtonAt(new Box(line.X + width + ui.Px(8), line.Y + ui.Px(3), ui.ButtonWidth("Open problem reports", Shapes.Folder), ui.Px(34)), "Open problem reports", icon: Shapes.Folder)) ui.Host.OpenLink(memory.Reports);
            ui.Space(6);
            ui.Paragraph("Recordings hold the names of everybody who drove: keep them to yourself. Problem reports hold none and can be sent to others.", UiTheme.Soft, ui.Small);
            ui.Space(6);
            ui.Divider();
            ui.Space(6);
        }
        if (memory.Sessions.Count > 0 && AskRow(ui, "Erase all sessions", "Every entry above with its recording and its numbers. Marked drivers stay marked."))
        {
            memory.EraseAll();
            _chosen = "";
            ui.Toast("Erased");
        }
        DrawLearned(ui, memory);
    }

    private void DrawLearned(Ui ui, IPastRaces memory)
    {
        var places = memory.Knowledge.Places;
        var names = NamesOf(memory.Sessions);
        if (ui.Filter.Length == 0)
        {
            var (tracks, cars) = (places.Select(place => place.Track).Distinct().Count(track => names.ContainsKey(track)), places.Select(place => place.Car).Distinct().Count(car => names.ContainsKey(car)));
            ui.Paragraph(places.Count == 0 ? "The app has not learned anything yet. It learns pace, fuel use, tyre wear, corners and your habits while you drive."
                : $"From your sessions the app has learned {places.Sum(place => place.Files)} things about {tracks} tracks and {cars} cars: pace, fuel use, tyre wear, corners, your habits.", UiTheme.Text);
            if (memory.Knowledge.LeftAlone is > 0 and var bad) ui.Paragraph($"{bad} files could not be read. They are left alone until you erase them here.", UiTheme.Warn);
        }
        if (places.Count == 0) return;
        ui.Choice("Forget which track", ref _track, Choices("All tracks", places.Select(place => place.Track)));
        ui.Choice("Forget which car", ref _car, Choices("All cars", places.Select(place => place.Car)));
        if (!AskRow(ui, "Erase what was learned", "What the app learns in the running session is lost too. Recordings and past sessions stay.")) return;
        memory.Knowledge.Erase(track: _track, car: _car);
        (_track, _car) = ("", "");
        ui.Toast("Erased");

        List<(string, string)> Choices(string all, IEnumerable<string> folders) =>
            [("", all), .. folders.Distinct().Where(names.ContainsKey).OrderBy(folder => names[folder], StringComparer.OrdinalIgnoreCase).Select(folder => (folder, names[folder]))];
    }

    /// <summary>The learned files know tracks and cars only by the names of their folders; the past sessions know what people call them.</summary>
    private static Dictionary<string, string> NamesOf(IReadOnlyList<SessionRecord> sessions)
    {
        var names = new Dictionary<string, string>();
        foreach (var session in sessions)
        {
            if (session.TrackKey.Length > 0) names.TryAdd(FileName.Unique(session.TrackKey), session.Track);
            if (session.CarPath.Length > 0) names.TryAdd(FileName.Unique(session.CarPath), session.Car);
        }
        return names;
    }

    private bool AskRow(Ui ui, string title, string help) =>
        ui.Row(title, help, 260, out var place) && AskFirst(ui, place with { Y = place.Y + ((place.Height - ui.Px(34)) / 2) }, title, "Erase", "");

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

    private static string KindOf(SessionKind kind) => kind switch { SessionKind.WarmUp => "Warm-up", SessionKind.Unknown => "Session", _ => kind.ToString() };

    private static string GameOf(Sim sim) => sim switch { Sim.IRacing => "iRacing", Sim.LeMansUltimate => "LMU", Sim.RFactor2 => "rFactor 2", _ => "" };

    private static string ResultOf(SessionRecord session) => session switch
    {
        { Kind: not SessionKind.Race } => $"{session.Laps} laps",
        { End: SessionEnd.Disqualified } => "disqualified",
        { End: SessionEnd.Retired } or { End: SessionEnd.Left, Laps: < 2 } => $"out on lap {session.Laps + 1}",
        { ClassPlace: > 0 } => $"{session.ClassPlace} of {session.CarsInClass}",
        _ => $"{session.Laps} laps",
    };

    private static string GroundOf(SessionRecord session) => session switch { { Wettest: 0 } => "", { Wettest: <= 2 } => "Dry", { Driest: >= 3 } => "Wet", _ => "Wet and dry" };
}
