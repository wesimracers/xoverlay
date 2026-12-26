using System.Globalization;
using System.Text.Json;
using Wsr.Core.Chat;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Util;

namespace Wsr.Core.Settings;

/// <summary>The files of Overlay Manager 1.2 as text. Missing ones are empty.</summary>
/// <param name="Review">race_review_state.json: only used to give marked drivers their names.</param>
/// <param name="Changed">When the settings were last written.</param>
public sealed record OldFiles(string Overlay, string Blacklist = "", string Review = "", DateTime Changed = default)
{
    /// <summary>The settings of its race chat, which lay in a folder of their own. No sign-in and no key is in them.</summary>
    public string Chat { get; init; } = "";

    /// <summary>Null when this folder has none or does not let us read. Nothing is ever written there.</summary>
    public static OldFiles? Read(string folder)
    {
        return Text("overlay.json") is { } overlay ? new OldFiles(overlay, Text("blacklist.json") ?? "", Text("race_review_state.json") ?? "", File.GetLastWriteTime(Path.Combine(folder, "overlay.json"))) : null;

        string? Text(string name)
        {
            try
            {
                var path = Path.Combine(folder, name);
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}

/// <summary>What came out of an import, in plain sentences for the driver.</summary>
public sealed record ImportReport(IReadOnlyList<string> Taken, IReadOnlyList<string> Left, IReadOnlyList<DriverMark> Marks)
{
    /// <summary>The widget at Pulsoid with his pulse, empty = none. Private: it belongs into the secret store and nowhere else.</summary>
    public string Widget { get; init; } = "";
}

/// <summary>
/// Brings the settings of Overlay Manager 1.2 into this app. Pure: it reads texts and never touches the old files. The old
/// look was another one, so only what the driver himself had changed there is taken over; everything else gets the new
/// start values. Missing or strange values are left out one by one, they never stop the rest.
/// </summary>
public static class OldImport
{
    /// <summary>A window of the old app: its name here, the start values it was shipped with, and how many table rows it shows at most (0 = always its full height).</summary>
    private sealed record OldWindow(string Name, string Id, int X, int Y, int Width, int Height, int Rows, string Settings, string Columns);

    /// <summary>Columns as "id label width", a "-" in front = off.</summary>
    private static readonly OldWindow[] Windows =
    [
        new("relative", "relative", 20, 180, 365, 166, 0, "relative_settings", "-pos POS 20,-num # 25,brand BR 25,ir SDr 38,-int INT 35,flag FLAG 35,p P 24,best BEST 45,avg AVG 48,last LAST 48,inc INC 24,pen PEN 30,tire T 12,lppit LPIT 30,-report RPT 20,-gap GAP 36"),
        new("standings", "standings", 1220, 20, 500, 300, 25, "standings_settings", "pos POS 24,num # 25,brand BR 25,ir SDr 38,gap GAP 36,int INT 36,best BEST 48,avg AVG 48,last LAST 48,inc INC 24,pen PEN 40,tire T 13,lppit LPIT 35,pittime PIT 50"),
        new("longest_sector", "sectors", 20, 660, 328, 300, 8, "longest_sector_settings", ""),
        new("info", "info", 1220, 180, 365, 20, 0, "info_settings", "laps LAPS 50,time TIME 100,simtime S 70,realtime R 70,inc I 70"),
        new("weather", "weather", 20, 340, 730, 20, 0, "weather_settings", "rubber Rubber 140,temp Temp 70,track Track 70,wet Wet 90,condition  269,prec Prec 80"),
        new("fuel", "fuel", 620, 180, 365, 20, 0, "fuel_settings", "last LAST 70,avg AVG 70,fuel F 90,cons C 45,refuel R 45"),
        new("rpm", "rpm", 20, 20, 570, 10, 0, "", ""),
        new("input", "inputs", 620, 20, 570, 135, 0, "", ""),
        new("tyres", "tyres", 620, 340, 280, 160, 0, "", ""),
        new("alert", "alerts", 1220, 340, 220, 80, 0, "", ""),
        new("hr", "heart", 20, 500, 120, 80, 0, "", ""),
        new("wind", "wind", 1220, 500, 110, 110, 0, "", ""),
    ];

    /// <summary>What an old column is called here. The first name that the overlay knows counts; the same name needs no entry.</summary>
    private static readonly Dictionary<string, string[]> ColumnNames = new()
    {
        ["num"] = ["number"], ["brand"] = ["car"], ["ir"] = ["rating"], ["int"] = ["interval"], ["p"] = ["gained"], ["avg"] = ["average"], ["inc"] = ["incidents"], ["pen"] = ["penalty"], ["tire"] = ["tyre"],
        ["lppit"] = ["since-stop"], ["pittime"] = ["pit-time", "status"], ["simtime"] = ["game-clock"], ["realtime"] = ["clock"], ["temp"] = ["air"], ["prec"] = ["rain"], ["fuel"] = ["left"], ["cons"] = ["used"], ["refuel"] = ["add"],
    };

    /// <summary>Numbers and switches of the old overlays: where they were, their old start value, and the option they are now.</summary>
    private static readonly (string Settings, string Name, double Start, string Overlay, string Option)[] Options =
    [
        ("relative_settings", "rows_ahead", 2, "relative", "ahead"), ("relative_settings", "rows_behind", 2, "relative", "behind"), ("relative_settings", "avg_laps", 5, "relative", "average-laps"),
        ("standings_settings", "rows_ahead", 3, "standings", "ahead"), ("standings_settings", "rows_behind", 3, "standings", "behind"), ("standings_settings", "top_per_class", 3, "standings", "top"),
        ("standings_settings", "avg_laps", 5, "standings", "average-laps"), ("standings_settings", "show_top_last_laps", 1, "standings", "best-laps"), ("input_settings", "window_seconds", 12, "inputs", "seconds"),
    ];

    /// <summary>The four warnings there were, with the start value of their priority (1 wins) and what they are called now.</summary>
    private static readonly (string Name, double Start, string Kind)[] Warnings = [("priority_alert", 1, "closing"), ("priority_yellow", 2, "yellow"), ("priority_dirty", 3, "debris"), ("priority_blue", 4, "blue")];

    /// <summary>What starts anew here, with its old start values: whoever had changed it should know.</summary>
    private static readonly (string Settings, string InWords, (string Name, double Start)[] Values)[] NotTaken =
    [
        ("tyre_settings", "the tyre temperatures", [("cold_temp", 60), ("warm_temp", 75), ("ideal_high", 95), ("hot_temp", 105)]),
    ];

    /// <summary>Allowed as long as the driver had not made a list of his own: name and program.</summary>
    private const string AllowedFromTheStart = "Apple Music:AppleMusic,Notes:Microsoft.Notes,Notepad:Notepad,Snipping Tool:SnippingTool,Windows PowerShell:powershell,PowerShell:pwsh,Console windows:conhost,OpenConsole:OpenConsole,Windows Terminal:WindowsTerminal";

    /// <param name="into">Is changed: everything else in it stays as it is.</param>
    /// <param name="overlays">The overlays of this app; settings for others are kept for a later version.</param>
    /// <param name="screens">The monitors as they are now, the one with the game first.</param>
    public static ImportReport Apply(OldFiles files, AppSettings into, IReadOnlyList<OverlaySpec> overlays, IReadOnlyList<Screen> screens, DateTimeOffset now)
    {
        List<string> taken = [], left = [];
        var widget = "";
        using var parsed = Parse(files.Overlay);
        if (parsed is { RootElement: { ValueKind: JsonValueKind.Object } old })
        {
            TakeLook(old, into.Look);
            TakeOverlays(old, into, overlays, screens, taken, left);
            TakeRaceRules(old, into.Race, taken);
            TakeProtection(Child(old, "race_protection"), into.Shield, taken, left);
            TakeGarageCover(old, into.Stream, taken);
            var anew = NotTaken.Where(entry => entry.Values.Any(value => (Number(Child(old, entry.Settings), value.Name) ?? value.Start) != value.Start)).Select(entry => entry.InWords).ToArray();
            if (anew.Length > 0) left.Add($"Not taken over: {Format.List(anew)}.");
            widget = WidgetIn(old);
            if (widget.Length > 0) taken.Add("Your heart rate from Pulsoid");
            else if (Text(Child(old, "heart_settings"), "widget_url").Length > 0) left.Add("Heart rate: the old address leads to no widget of Pulsoid. The page Chat shows how to get one.");
            if (Flag(Child(Child(old, "windows"), "racechat"), "enabled") == true)
            {
                TakeChat(files.Chat, into.Chat, taken);
                left.Add("Race chat: sign in once more, on the page Chat. The old sign-ins work only in the old app.");
            }
        }
        else if (files.Overlay.Length > 0) left.Add("The settings of Overlay Manager could not be read.");
        var marks = Marks(files, now, left);
        if (marks.Count > 0) taken.Add(Format.Count(marks.Count, "marked driver"));
        return new ImportReport(taken, left, marks) { Widget = widget };
    }

    /// <summary>The widget with which Overlay Manager shows his pulse, empty = none. For whoever brought his settings along before this app could read one.</summary>
    public static string WidgetIn(OldFiles files)
    {
        using var parsed = Parse(files.Overlay);
        return parsed is null ? "" : WidgetIn(parsed.RootElement);
    }

    private static string WidgetIn(JsonElement old) => Pulsoid.WidgetIn(Text(Child(old, "heart_settings"), "widget_url"));

    /// <summary>The id under which he had registered his chat at Twitch still counts: with it he only has to sign in.</summary>
    private static void TakeChat(string settings, ChatSettings chat, List<string> taken)
    {
        using var parsed = Parse(settings);
        if (parsed is not { RootElement: { ValueKind: JsonValueKind.Object } old }) return;
        List<string> found = [];
        if (Text(old, "twitch_client_id") is { Length: > 0 and <= 100 } id && id.All(char.IsAsciiLetterOrDigit))
        {
            (chat.TwitchClient, chat.TwitchChannel, chat.Twitch) = (id, Text(old, "twitch_channel"), true);
            found.Add("Twitch");
        }
        if (Text(old, "discord_channels").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } channels && channels.All(channel => channel.All(char.IsAsciiDigit)))
        {
            (chat.DiscordChannels, chat.Discord) = ([.. channels], true);
            found.Add("Discord");
        }
        if (found.Count > 0) taken.Add($"Race chat: your channels at {Format.List(found)}");
    }

    // ---- look ----

    /// <summary>The font size at which digits are as tall as they were in the old font, Consolas, at this many points.</summary>
    private static float PixelsOf(double points, Screen screen) => (float)points * (96 / 72f) * screen.Scale * (0.64f / 0.7f);

    private static void TakeLook(JsonElement old, LookSettings look)
    {
        var ui = Child(old, "ui");
        if (Text(ui, "font_family") is { Length: > 0 and < 64 } font && font != "Consolas") look.Font = font;
        // Rows follow the text by themselves now. Only somebody who had set them wanted them closer or wider.
        const double usual = 18 / 10.0;
        if (Number(ui, "row_height") is { } rows && rows != 18 && rows / (Number(ui, "font_size") ?? 10) / usual is var wider && Math.Abs(wider - 1) > 0.1) look.RowSpacing = Math.Clamp(MathF.Round((float)wider * 1.42f, 2), 1.1f, 2.2f);
        if (Number(ui, "padding_x") is { } padding && padding != 3) look.Padding = Math.Clamp((float)padding / 3, 0.5f, 3);
    }

    // ---- overlays ----

    private static void TakeOverlays(JsonElement old, AppSettings into, IReadOnlyList<OverlaySpec> overlays, IReadOnlyList<Screen> screens, List<string> taken, List<string> left)
    {
        var windows = Child(old, "windows");
        var globalPoints = Number(Child(old, "ui"), "font_size") is { } points and > 0 ? points : 10;
        var rowHeight = Number(Child(old, "ui"), "row_height") is { } height and > 0 ? height : 18;
        int count = 0, moved = 0;
        List<string> outside = [], columns = [];
        if (windows.ValueKind == JsonValueKind.Object) into.BeginWith(Sim.IRacing);
        // Text is at least as large as it was, and never smaller than where an overlay starts.
        var ordinary = screens[0].ValuePixels(into.Look);
        var all = globalPoints < 100 ? MathF.Round(Math.Clamp(PixelsOf(globalPoints, screens[0]) / ordinary, 1, 2) * 20) / 20 : 1;
        foreach (var overlay in overlays) into.EditOverlay(overlay).TextSize = Math.Max(overlay.HundredPercent, all);
        foreach (var known in Windows)
        {
            var window = Child(windows, known.Name);
            if (window.ValueKind != JsonValueKind.Object) continue;
            var spec = overlays.FirstOrDefault(overlay => overlay.Id == known.Id);
            var settings = spec is not null ? into.EditOverlay(spec) : into.Overlays.TryGetValue(known.Id, out var kept) ? kept : into.Overlays[known.Id] = new OverlaySettings();
            count++;
            settings.On = Flag(window, "enabled") ?? true;
            settings.ShowInGarage = Flag(window, "show_in_garage") ?? settings.ShowInGarage;
            // A smaller one stays smaller than the others. A larger one gets the size it had, unless that is reached already.
            if (Number(window, "font_size") is { } own and > 0)
                settings.TextSize = Math.Clamp(MathF.Round(own < globalPoints ? settings.TextSize * (float)(own / globalPoints) : Math.Max(settings.TextSize, PixelsOf(own, screens[0]) / ordinary), 2), 0.6f, 4);
            switch (Place(window, known, rowHeight, spec, settings, screens))
            {
                case true: moved++; break;
                case false when settings.On: outside.Add(spec?.Title ?? known.Id); break;
            }
            if (spec is not null && TakeColumns(Child(old, known.Settings), known, spec, settings)) columns.Add(spec.Title);
        }
        foreach (var (group, name, start, overlay, option) in Options)
            if (overlays.FirstOrDefault(spec => spec.Id == overlay) is { } spec && Number(Child(old, group), name) is { } value && value != start) TakeOption(spec, option, value, into.EditOverlay(spec));
        if (overlays.FirstOrDefault(spec => spec.Id == "alerts") is { } alerts) TakeWarnings(Child(old, "alert_settings"), alerts, into);
        if (count > 0) taken.Add($"{(count == 1 ? "1 overlay: whether it is on" : $"{count} overlays: which are on")}{(moved > 0 ? ", and the places on the screen in iRacing" : "")}");
        if (columns.Count > 0) taken.Add($"Your columns in {Format.List(columns)}");
        if (outside.Count > 0) left.Add($"{string.Join(", ", outside)}: the old place is outside of your screens now, so {(outside.Count == 1 ? "it has its" : "they have their")} start place.");
    }

    /// <summary>
    /// Old places were counted from the top left corner of the main monitor, in pixels as Windows shows them to simple
    /// programs: at 150% a 3840 pixels wide monitor has only 2560. True = placed, false = outside, null = never moved.
    /// </summary>
    private static bool? Place(JsonElement window, OldWindow known, double rowHeight, OverlaySpec? spec, OverlaySettings settings, IReadOnlyList<Screen> screens)
    {
        if (Number(window, "x") is not { } x || Number(window, "y") is not { } y || Math.Abs(x) > 50000 || Math.Abs(y) > 50000) return null;
        var width = Math.Clamp(Number(window, "width") ?? known.Width, 8, 10000);
        var height = Math.Clamp(Number(window, "height") ?? known.Height, 4, 10000);
        // The height of a table was only the most it could have: a short table at the top must not count as one in the middle.
        var seen = known.Rows > 0 ? Math.Min(height, known.Rows * rowHeight) : height;
        var screen = screens.FirstOrDefault(monitor => Contains(monitor, x + (width / 2), y + (seen / 2))) ?? screens.FirstOrDefault(monitor => Contains(monitor, x + 4, y + 4));
        if (spec is { FreeSize.Width: > 0 } && (width != known.Width || height != known.Height))
        {
            var scale = (screen ?? screens[0]).Scale;
            (settings.Width, settings.Height) = ((int)(width * scale), (int)(height * scale));
        }
        if (IsStartPlace(x, y, width, height, known, screens.FirstOrDefault(monitor => monitor.Primary) ?? screens[0])) return null;
        if (screen is null) return false;
        var area = screen.Area;
        var place = new Box(area.X + (int)((x - area.X) * screen.Scale), area.Y + (int)((y - area.Y) * screen.Scale), (int)(width * screen.Scale), (int)(seen * screen.Scale));
        Placement.Store(settings, place, area, screen.Primary ? "" : screen.Id);
        return true;

        static bool Contains(Screen monitor, double x, double y) =>
            x >= monitor.Area.X && y >= monitor.Area.Y && x < monitor.Area.X + (monitor.Area.Width / monitor.Scale) && y < monitor.Area.Y + (monitor.Area.Height / monitor.Scale);
    }

    /// <summary>
    /// The old app moved windows too: its first start pushed all of them into the screen, and Relative and Standings grew to
    /// the left when their columns needed it. Such a place is no choice of the driver.
    /// </summary>
    private static bool IsStartPlace(double x, double y, double width, double height, OldWindow known, Screen main)
    {
        var left = Math.Clamp(known.X, 0, Math.Max(0, (main.Work.Width / main.Scale) - known.Width));
        var top = Math.Clamp(known.Y, 0, Math.Max(0, (main.Work.Height / main.Scale) - height));
        return Math.Abs(y - top) <= 1 && (Math.Abs(x - left) <= 1 || Math.Abs(x - Math.Max(0, left + known.Width - width)) <= 1);
    }

    /// <summary>
    /// Order, headings and widths, but only when the driver had changed which columns there are; of headings alone only the
    /// headings. Returns true when something came along.
    /// </summary>
    private static bool TakeColumns(JsonElement group, OldWindow known, OverlaySpec spec, OverlaySettings settings)
    {
        if (known.Columns.Length == 0 || !group.TryGet("columns", out var list) || list.ValueKind != JsonValueKind.Array) return false;
        var start = known.Columns.Split(',').Select(text => text.TrimStart('-').Split(' ') is [var id, var label, var width] ? (Id: id, Label: label, Width: double.Parse(width), On: text[0] != '-') : default).ToArray();
        var columns = new List<ColumnSettings>();
        var same = true;
        var at = 0;
        foreach (var column in list.EnumerateArray())
        {
            if (Text(column, "id") is not { Length: > 0 } id) continue;
            var usual = start.FirstOrDefault(candidate => candidate.Id == id);
            var on = Flag(column, "enabled") ?? true;
            // The old app switched the number on by itself when it began to mark drivers.
            same &= at < start.Length && start[at].Id == id && (on == usual.On || id == "num");
            at++;
            if (New(id, spec) is not { } now || columns.Exists(done => done.Id == now.Id)) continue;
            // Headings were always shown in capitals, and one that was emptied became the id.
            var label = Text(column, "label").ToUpperInvariant();
            var width = Number(column, "width") ?? 0;
            columns.Add(new ColumnSettings
            {
                // The seconds on the road were broken there, so many drivers had switched them off. They are the point of this overlay.
                Id = now.Id, On = on || now.Id == "interval", Header = label.Equals(usual.Label, StringComparison.OrdinalIgnoreCase) || label.Equals(id, StringComparison.OrdinalIgnoreCase) || label.Length > 12 ? "" : label,
                // A narrower one fitted the old font, here it would cut off numbers. The car number was widened by the old app itself.
                Digits = usual.Width > 0 && id != "num" && width > usual.Width + 2 ? Math.Min(MathF.Round((float)(now.Digits * width / usual.Width), 1), 60) : 0,
            });
        }
        if (same) columns = [.. spec.Columns.Select(now => new ColumnSettings { Id = now.Id, On = now.OnByDefault, Header = columns.Find(column => column.Id == now.Id)?.Header ?? "" }).Where(column => column.Header.Length > 0)];
        if (columns.Count == 0) return false;
        settings.Columns = columns;
        return true;
    }

    private static ColumnSpec? New(string id, OverlaySpec spec)
    {
        foreach (var name in ColumnNames.GetValueOrDefault(id) ?? [id])
            if (spec.Columns.FirstOrDefault(column => column.Id == name) is { } found) return found;
        return spec.Columns.FirstOrDefault(column => column.Id == id);
    }

    /// <summary>They keep the order that the driver gave them, in the places they have among the others here.</summary>
    private static void TakeWarnings(JsonElement group, OverlaySpec spec, AppSettings into)
    {
        var known = Warnings.Select(warning => (warning.Kind, warning.Start, Rank: Number(group, warning.Name) ?? warning.Start)).ToList();
        if (known.TrueForAll(warning => warning.Rank == warning.Start) || spec.Options.OfType<OrderOption>().FirstOrDefault() is not { } order) return;
        var chosen = new Queue<string>(known.OrderBy(warning => warning.Rank).Select(warning => warning.Kind));
        into.EditOverlay(spec).Options[order.Id] = string.Join(',', order.Items.Select(item => known.Exists(warning => warning.Kind == item.Value) ? chosen.Dequeue() : item.Value));
    }

    private static void TakeOption(OverlaySpec spec, string option, double value, OverlaySettings settings)
    {
        switch (spec.Options.FirstOrDefault(known => known.Id == option))
        {
            case NumberOption number: settings.Options[option] = Math.Clamp(value, number.Min, number.Max).ToString("0.###", CultureInfo.InvariantCulture); break;
            case SwitchOption: settings.Options[option] = value != 0 ? "on" : "off"; break;
        }
    }

    // ---- everything else ----

    private static void TakeRaceRules(JsonElement old, RaceSettings race, List<string> taken)
    {
        var fuel = Child(old, "fuel_settings");
        var alert = Child(old, "alert_settings");
        race.FuelLaps = (int)Within(fuel, "avg_window_laps", 1, 30, race.FuelLaps);
        race.FuelPercentile = (int)Within(fuel, "consumption_percentile", 1, 100, race.FuelPercentile);
        race.FuelMargin = Within(fuel, "extra_consumption_pct", 0, 50, race.FuelMargin);
        race.FuelReserve = Within(fuel, "reserve_liters", 0, 30, race.FuelReserve);
        race.MostFuelPerLap = Within(fuel, "max_lap_fuel", 1, 500, race.MostFuelPerLap);
        race.ClosingRate = Within(alert, "rate_threshold", 0.1f, 3, race.ClosingRate);
        race.ClosingGap = Within(alert, "gap_max_sec", 1, 30, race.ClosingGap);
        race.ClosingTime = Within(alert, "history_seconds", 0.5f, 5, race.ClosingTime);
        if (fuel.ValueKind == JsonValueKind.Object || alert.ValueKind == JsonValueKind.Object) taken.Add("Your fuel rules and the closing alert");
        var cars = 0;
        var shift = Child(Child(old, "rpm_settings"), "max_rpm_by_car");
        if (shift.ValueKind != JsonValueKind.Object) return;
        foreach (var car in shift.EnumerateObject())
        {
            // Cars known only by a number ("id:122") have no meaning here.
            if (!car.Name.StartsWith("path:", StringComparison.Ordinal) || AsNumber(car.Value) is not ({ } rpm and > 1000 and < 25000)) continue;
            race.RedlineByCar[car.Name["path:".Length..]] = (int)rpm;
            cars++;
        }
        if (cars > 0) taken.Add(cars == 1 ? "The shift point of 1 car" : $"The shift points of {cars} cars");
    }

    private static void TakeProtection(JsonElement old, ShieldSettings shield, List<string> taken, List<string> left)
    {
        if (old.ValueKind != JsonValueKind.Object) return;
        shield.On = Flag(old, "enabled") ?? shield.On;
        shield.LockFocus = Flag(old, "focus_timeout") ?? shield.LockFocus;
        shield.BlockAll = Flag(old, "block_elevation") ?? shield.BlockAll;
        if (old.TryGet("alert_monitor", out var target) && target.ValueKind == JsonValueKind.String)
        {
            // Empty was "hide them". The switch "redirect_always" was something else: also without a game.
            var monitor = target.GetString()!;
            (shield.MovePopupsToOtherMonitor, shield.OtherMonitor) = (monitor.Length > 0, monitor == "auto" ? "" : monitor);
        }
        shield.OwnActionGrace = Within(old, "input_grace_ms", 0, 15000, shield.OwnActionGrace * 1000) / 1000;
        IEnumerable<AllowedApp> apps = old.TryGet("allowed_apps", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(app => new AllowedApp { Name = Text(app, "label"), Process = Text(app, "process"), Path = Text(app, "path") })
            : AllowedFromTheStart.Split(',').Select(text => text.Split(':')).Select(parts => new AllowedApp { Name = parts[0], Process = parts[1] });
        foreach (var app in apps)
            if ((app.Process.Length > 0 || app.Path.Length > 0) && !shield.AllowedApps.Exists(known => known.Process == app.Process && known.Path == app.Path)) shield.AllowedApps.Add(app);
        taken.Add("The programs that may come to the front while you race");
        if (shield.On) left.Add("Notifications and security questions of Windows are not held back by this app. Its page Quiet says how to keep them away.");
    }

    /// <summary>Somebody who hides his garage from viewers must not find it open on his next stream.</summary>
    private static void TakeGarageCover(JsonElement old, StreamSettings stream, List<string> taken)
    {
        var look = Child(old, "garage_settings");
        if (Flag(Child(Child(old, "windows"), "garage"), "enabled") != true) return;
        stream.GarageCover = true;
        if (Text(look, "bg_color") is { } back && Rgba.TryParse(back, out _) && back != "#101010") stream.GarageColor = back;
        if (Text(look, "fg_color") is { } ink && Rgba.TryParse(ink, out _) && ink != "#FFFFFF") stream.GarageTextColor = ink;
        if (Flag(look, "show_label") == false) stream.GarageText = "";
        else if (Text(look, "label") is { Length: > 0 and <= 60 } label && label != "GARAGE") stream.GarageText = label;
        taken.Add("The garage cover for OBS, at the same address");
    }

    /// <summary>The old list holds only numbers. Names come from the races the old app remembers.</summary>
    private static List<DriverMark> Marks(OldFiles files, DateTimeOffset now, List<string> left)
    {
        var marks = new List<DriverMark>();
        using var list = Parse(files.Blacklist);
        if (list is null)
        {
            if (files.Blacklist.Length > 0) left.Add("The list of marked drivers could not be read.");
            return marks;
        }
        var names = new Dictionary<long, string>();
        using var review = Parse(files.Review);
        if (review is not null) CollectNames(review.RootElement, names, depth: 0);
        if (!list.RootElement.TryGet("ids", out var ids) || ids.ValueKind != JsonValueKind.Array) return marks;
        foreach (var entry in ids.EnumerateArray())
            if (entry.ValueKind is JsonValueKind.Number or JsonValueKind.String && AsNumber(entry) is { } id and > 0 and < 1e15 && id == Math.Floor(id) && !marks.Exists(known => known.DriverId == (long)id))
                marks.Add(new DriverMark(Sim.IRacing, (long)id, names.GetValueOrDefault((long)id, ""), "", now));
        return marks;
    }

    private static void CollectNames(JsonElement element, Dictionary<long, string> names, int depth)
    {
        if (depth > 6) return;
        if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) CollectNames(item, names, depth + 1);
        if (element.ValueKind != JsonValueKind.Object) return;
        if (Number(element, "id") is { } id and > 0 and < 1e15 && Text(element, "name") is { Length: > 0 and < 100 } name) names[(long)id] = name;
        foreach (var member in element.EnumerateObject()) CollectNames(member.Value, names, depth + 1);
    }

    // ---- reading what may be missing or strange ----

    private static JsonDocument? Parse(string text)
    {
        try
        {
            return text.Length == 0 ? null : JsonDocument.Parse(text.TrimStart('\uFEFF'), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryGet(this JsonElement parent, string name, out JsonElement value)
    {
        value = default;
        return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out value);
    }

    private static JsonElement Child(JsonElement parent, string name) => parent.TryGet(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : default;

    private static string Text(JsonElement parent, string name) => parent.TryGet(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";

    private static double? Number(JsonElement parent, string name) => parent.TryGet(name, out var value) ? AsNumber(value) : null;

    /// <summary>Numbers were also written as text, and switches as true and false.</summary>
    private static double? AsNumber(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number when value.TryGetDouble(out var number) && double.IsFinite(number) => number,
        JsonValueKind.String when double.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) => number,
        JsonValueKind.True => 1,
        JsonValueKind.False => 0,
        _ => null,
    };

    private static bool? Flag(JsonElement parent, string name) => Number(parent, name) is { } number ? number != 0 : null;

    private static float Within(JsonElement parent, string name, float min, float max, float fallback) => Number(parent, name) is { } value ? Math.Clamp((float)value, min, max) : fallback;
}
