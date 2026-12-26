using Wsr.Core.Drawing;
using Wsr.Core.Games;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>Every lap of the last drives with its ride heights. They come out of the games' own telemetry files and are only read while he stands.</summary>
public sealed class LapPanel
{
    /// <summary>The newest files. iRacing begins a new one every time the driver gets into the car, so this is about ten evenings.</summary>
    private const int Files = 40;

    private enum Shown : byte { Lowest, Average, Highest }

    private static readonly string[] Places = ["Front L", "Front R", "Rear L", "Rear R", "Splitter"];
    private const int Splitter = 4;
    private static readonly int AgainIcon = Shapes.Add("M19.5 12 C19.5 16.2 16.2 19.5 12 19.5 C7.8 19.5 4.5 16.2 4.5 12 C4.5 7.8 7.8 4.5 12 4.5 C14.8 4.5 17.2 6 18.5 8.2 M19 3.5 L19 8.7 L13.8 8.7", stroked: true);

    /// <summary>What was read the last time, null before the first.</summary>
    private Found? _found;
    private Task<Found>? _reading;
    /// <summary>Ends the reading that is on.</summary>
    private Action _stop = static () => { };
    /// <summary>The first file of the drive that he wants to see.</summary>
    private string _wanted = "";
    private bool _isOld;
    private Shown _shown = Shown.Average;
    private double _drawnAt = double.NegativeInfinity;

    private sealed record Found(IReadOnlyList<RecordedSession> Drives, RecordedSession? Drive, IReadOnlyList<RecordedLap> Laps);

    /// <returns>True when there are no files at all: then it matters whether the game writes any.</returns>
    public bool Draw(Ui ui, IAppModel app)
    {
        // Whoever comes back to the page may have driven meanwhile.
        _isOld |= app.Status.Moving || ui.Host.Clock - _drawnAt > 3;
        _drawnAt = ui.Host.Clock;
        if (app.Status.Moving) Stop();
        else if (_isOld) Read(app.Service<ITelemetryFiles>());
        Take();
        if (_reading is not null) ui.WakeIn(0.2);

        using var card = ui.Card("Your laps", "Out of the telemetry files that your games write. They also hold the ride heights, which iRacing shows nowhere else.");
        var wait = app.Status.Moving ? "This is read as soon as you stand." : _reading is not null ? "Reading. A long drive takes some seconds." : "";
        if (_found is not { Drive: { } drive } found)
        {
            ui.Paragraph(wait.Length > 0 ? wait : "There are no files yet. When iRacing writes them, you choose below. Le Mans Ultimate writes them when its own recording is switched on.", UiTheme.Soft);
            return wait.Length == 0;
        }
        var line = ui.Take(ui.Px(40)) with { Height = ui.Px(34) };
        if (ui.ChoiceAt(line with { Width = line.Width - line.Height - ui.Px(4) }, "Drive", ref _wanted, [.. found.Drives.Select(one => (one.Files[0], NameOf(app, one)))])
            | (ui.IconAt(new Box(line.Right - line.Height, line.Y, line.Height, line.Height), "Look again", AgainIcon) && _reading is null)) (_isOld, _) = (true, ui.Changed());
        ui.Space(8);
        if (found.Laps.Count == 0 || _wanted != drive.Files[0])
        {
            ui.Paragraph(wait.Length > 0 ? wait : "There is no lap in it.", UiTheme.Soft);
            return false;
        }
        DrawAll(ui, found.Laps, app.Service<ICarLibrary>().Find(drive.Car)?.RideHeight);
        DrawLaps(ui, found.Laps);
        return false;
    }

    private void Read(ITelemetryFiles files)
    {
        Stop();
        var stop = new CancellationTokenSource();
        (_stop, _isOld, _reading) = (stop.Cancel, false, ReadAsync(files, _wanted, stop.Token));
    }

    private static async Task<Found> ReadAsync(ITelemetryFiles files, string wanted, CancellationToken stop)
    {
        var drives = await files.NewestAsync(Files, stop).ConfigureAwait(false);
        var drive = drives.FirstOrDefault(one => one.Files[0] == wanted) ?? (drives is [var newest, ..] ? newest : null);
        return new Found(drives, drive, drive is null ? [] : await files.LapsAsync(drive, stop).ConfigureAwait(false));
    }

    private void Stop()
    {
        if (_reading is not null) _stop();
        _reading = null;
    }

    private void Take()
    {
        if (_reading is not { IsCompleted: true } done) return;
        _reading = null;
        if (done.Exception is { } error) Log.Error("telemetry files", error);
        _found = done.IsCompletedSuccessfully ? done.Result : null;
        _wanted = _found?.Drive?.Files[0] ?? "";
    }

    private static string NameOf(IAppModel app, RecordedSession drive) =>
        string.Join(", ", new[] { $"{drive.At.ToLocalTime():d MMM HH:mm}", drive.Track, app.Service<ICarLibrary>().Find(drive.Car)?.Name ?? drive.Car, drive.Kind }.Where(part => part.Length > 0));

    // ---- all laps together ----

    private static bool IsClean(RecordedLap lap) => lap is { Complete: true, OutLap: false, InLap: false } && !float.IsNaN(lap.Time);

    private static void DrawAll(Ui ui, IReadOnlyList<RecordedLap> laps, RideHeightTarget? best)
    {
        var clean = laps.Where(IsClean).ToList();
        if (clean.MinBy(lap => lap.Time) is not { } fastest) return;
        Span<char> time = stackalloc char[16];
        ui.Value("Fastest lap", Format.LapTime(time, fastest.Time).ToString(), help: $"Lap {fastest.Number}. {(clean.Count == 1 ? "It is the only clean one." : $"One of {clean.Count} clean ones.")}");
        End("Front ride height", 0, best?.Front ?? float.NaN);
        End("Rear ride height", 2, best?.Rear ?? float.NaN);
        var dips = clean.Sum(lap => Math.Max(0, lap.SplitterDips));
        if (clean.Exists(lap => lap.SplitterDips >= 0)) ui.Value("Splitter on the ground", dips == 1 ? "once" : $"{dips} times", help: "Separate moments below 0 mm in all clean laps.");

        void End(string title, int left, float target)
        {
            var mean = clean.Where(lap => lap.Heights.Count > left + 1).Select(lap => (lap.Heights[left].Mean + lap.Heights[left + 1].Mean) * 500).Where(float.IsFinite).DefaultIfEmpty(float.NaN).Average();
            if (float.IsNaN(mean)) return;
            var away = mean - target;
            ui.Value(title, $"{mean:0.0} mm", help: float.IsNaN(target) ? "On average over all clean laps."
                : $"On average over all clean laps. {(best!.Checked ? "Best" : "Probably best")} for this car: {target:0.#} mm, so you are {(MathF.Abs(away) < 0.5f ? "right there" : $"{MathF.Abs(away):0.0} mm {(away > 0 ? "above" : "below")} it")}.");
        }
    }

    // ---- lap by lap ----

    private void DrawLaps(Ui ui, IReadOnlyList<RecordedLap> laps)
    {
        var heights = Enumerable.Range(0, Places.Length).Where(place => laps.Any(lap => lap.Heights.Count > place && !float.IsNaN(lap.Heights[place].Mean))).ToList();
        var hasDips = laps.Any(lap => lap.SplitterDips >= 0);
        if (heights.Count > 0) ui.Segments("Ride heights in mm", ref _shown, [(Shown.Lowest, "Lowest"), (Shown.Average, "Average"), (Shown.Highest, "Highest")], "Without the pit lane.");
        ListColumn[] columns = [new("Stint", 0.9f), new("Lap", 0.8f), new("Time", 2.2f), .. heights.Select(place => new ListColumn(Places[place], place == Splitter ? 1.3f : 1.2f, TextAlign.Right)), .. hasDips ? [new ListColumn("Dips", 0.9f, TextAlign.Right)] : Array.Empty<ListColumn>()];
        var fastest = laps.Where(IsClean).MinBy(lap => lap.Time);
        ui.Table("laps", columns, laps.Count, -1, (row, column) =>
        {
            var lap = laps[row];
            var ink = lap == fastest ? UiTheme.Accent : IsClean(lap) ? UiTheme.Text : UiTheme.Soft;
            return column switch
            {
                0 => (row == 0 || laps[row - 1].Stint != lap.Stint ? $"{lap.Stint}" : "", UiTheme.Soft),
                1 => ($"{lap.Number}", ink),
                2 => (TimeOf(lap), ink),
                _ when column - 3 < heights.Count => (HeightOf(lap, heights[column - 3]), ink),
                _ => (lap.SplitterDips < 0 ? "" : $"{lap.SplitterDips}", ink),
            };
        });
    }

    /// <summary>"1:20.418", "1:45.210 out", "in", "not finished".</summary>
    private static string TimeOf(RecordedLap lap)
    {
        Span<char> buffer = stackalloc char[16];
        var time = lap.Complete && !float.IsNaN(lap.Time) ? Format.LapTime(buffer, lap.Time) : "";
        var kind = (lap.OutLap, lap.InLap) switch { (true, true) => "out and in", (true, _) => "out", (_, true) => "in", _ => time.Length > 0 ? "" : lap.Complete ? "no time" : "not finished" };
        return $"{time} {kind}".Trim();
    }

    private string HeightOf(RecordedLap lap, int place)
    {
        if (lap.Heights.Count <= place) return "";
        var range = lap.Heights[place];
        var metres = _shown switch { Shown.Lowest => range.Low, Shown.Highest => range.High, _ => range.Mean };
        return float.IsNaN(metres) ? "" : $"{metres * 1000:0.0}";
    }
}
