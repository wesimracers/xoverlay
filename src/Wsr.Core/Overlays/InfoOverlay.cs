using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>One line: the lap and how many there will be, the clocks, and how close the next penalty is.</summary>
/// <param name="time">The clock on the wall.</param>
public sealed class InfoOverlay(TimeProvider? time = null) : Overlay
{
    /// <summary>From this chance on the driver sees on which lap his points will be gone, and until it has fallen below the second one.</summary>
    private const float LikelyPenalty = 0.6f, NoLongerLikely = 0.5f;
    /// <summary>Share of the limit from which on the number stands out.</summary>
    private const float Close = 0.7f;
    /// <summary>Seconds. What lasts for days has no end.</summary>
    private const double Endless = 200_000;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private bool _likely;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "info", Title = "Info", Purpose = "How long is it still, and how close is a penalty?", Rate = 2, OnByDefault = true,
        Columns =
        [
            new("laps", "LAPS", "Your lap (and how many you will have done at the finish)", 7.7f, Align: TextAlign.Left) { Before = 10.8f, More = static info => HasThreeDigits(info) ? 3 : 0 },
            new("time", "TIME", "Time left (gone: in practice and in races over laps)", 6, Align: TextAlign.Left) { Before = 7.2f, More = static info => TableParts.IsLong(info) ? 1.1f : 0 },
            new("game-clock", "SIM", "Time of day in the game", 4.6f, Align: TextAlign.Left) { Before = 4.8f },
            new("clock", "PC", "Time of day here", 4.6f, Align: TextAlign.Left) { Before = 4.8f },
            new("incidents", "INC", "Points before a penalty (in LMU for track limits, not in rFactor 2)", 6, Not: Sim.RFactor2) { Before = 10, More = static info => HasThreeDigits(info) ? 1 : 0 },
        ],
        Options = [new SwitchOption("headers", "Column headers", "", true)],
    };

    /// <summary>Anybody can reach lap 100 in one of the sessions. By the clock the quickest cars do about 65 metres per second, all round Le Mans and Monza.</summary>
    private static bool HasThreeDigits(RaceInfo info) =>
        info.Sessions.Any(session => session.LapLimit > 0 ? session.LapLimit > 98 : session.TimeLimit * 65 > 98 * info.Track.LengthMetres && session.TimeLimit < Endless);

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (style.TableWidth, style.RowHeight + (style.Switch("headers") ? style.HeaderHeight : 0));

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        var y = style.Switch("headers") ? style.HeaderHeight : 0;
        Span<char> buffer = stackalloc char[16];
        foreach (var column in style.Columns)
        {
            var cell = new Box(column.X, y, column.Width, style.RowHeight);
            scoped ReadOnlySpan<char> heading = column.Header;
            var color = style.Theme.Label;
            switch (column.Spec.Id)
            {
                case "laps": Laps(list, style, cell, race); break;
                case "time":
                    // Before the start all of it is left. Over laps nobody waits for the clock, and in practice the driver wants to know how long he has been out.
                    var left = race.Session.Phase < SessionPhase.Racing ? race.Session.TimeLimit : race.Session.TimeLeft;
                    var countsDown = race.Session.IsForPlaces && race.Frame.LapLimit <= 0 && !double.IsNaN(left);
                    heading = countsDown ? "LEFT" : "TIME";
                    Clock(list, style, cell, countsDown ? left : race.Session.TimeGone);
                    break;
                case "game-clock": TimeOfDay(list, style, cell, race.Frame.TimeOfDay); break;
                case "clock": TimeOfDay(list, style, cell, (float)_time.GetLocalNow().TimeOfDay.TotalSeconds); break;
                case "incidents":
                    Points(list, style, cell, race);
                    if (race.Info.Sim == Sim.LeMansUltimate) heading = "LIMITS";
                    if (LapWithoutPoints(race.Incidents) is not (> 0 and var full)) break;
                    heading = Format.Line(buffer, $"FULL ~L{full}");
                    color = style.Theme.Text;
                    break;
            }
            if (y > 0) TableParts.Header(list, style, column, 0, heading, color);
        }
    }

    /// <summary>
    /// "18/42": on lap 18, and 42 laps of his own when the race is over, whatever other classes will have done. "42-43" while
    /// one lap more is about as likely.
    /// </summary>
    private static void Laps(DisplayList list, OverlayStyle style, Box cell, RaceState race)
    {
        Span<char> first = stackalloc char[12], rest = stackalloc char[26];
        var (lap, total, other) = (race.Me < 0 ? -1 : race.Frame.Cars[race.Me].Lap, race.Finish.LapsTotal, race.Finish.LapsTotalOther);
        // After the flag the game counts on, or forgets the car as soon as the driver gets out.
        if (total > 0 && (lap > total || race.Finish.Finished)) lap = total;
        scoped ReadOnlySpan<char> end = "";
        if (race.Session.IsRace)
        {
            var isOpen = other > 0 && other != total;
            end = total <= 0 ? "/--" : isOpen ? Format.Line(rest, $"/{Math.Min(total, other)}-{Math.Max(total, other)}") : Format.Line(rest, $"/{total}");
        }
        TableParts.Pair(list, style, cell, lap >= 0 ? Format.Whole(first, lap) : Format.Missing, end, lap >= 0 ? style.Theme.Key : style.Theme.Off);
    }

    private static void Clock(DisplayList list, OverlayStyle style, Box cell, double seconds)
    {
        Span<char> buffer = stackalloc char[24];
        TableParts.Value(list, style, cell, Format.Clock(buffer, seconds), double.IsNaN(seconds) ? Trust.Unknown : Trust.Measured, style.Theme.Key, style.ValueBold, TextAlign.Left);
    }

    /// <summary>Hours and minutes: seconds would only move.</summary>
    private static void TimeOfDay(DisplayList list, OverlayStyle style, Box cell, float seconds)
    {
        Span<char> buffer = stackalloc char[8];
        if (float.IsNaN(seconds))
        {
            list.Text(cell, Format.Missing, style.Value, style.Theme.Off);
            return;
        }
        var minutes = (int)(seconds / 60) % (24 * 60);
        (minutes / 60).TryFormat(buffer, out _, "00");
        buffer[2] = ':';
        (minutes % 60).TryFormat(buffer[3..], out _, "00");
        list.Text(cell, buffer[..5], style.Value, style.Theme.Text);
    }

    /// <summary>The lap on which his points will be full, for the heading above them. 0 as long as they will probably last.</summary>
    private int LapWithoutPoints(IncidentBook book)
    {
        _likely = book.PenaltyChance >= (_likely ? NoLongerLikely : LikelyPenalty);
        return _likely && book.GoneAtLap.IsKnown ? (int)book.GoneAtLap.Value : 0;
    }

    /// <summary>"14/25" with a bar that shows the way to the limit without reading, or filled when a single contact is a penalty.</summary>
    private static void Points(DisplayList list, OverlayStyle style, Box cell, RaceState race)
    {
        Span<char> first = stackalloc char[12], number = stackalloc char[12], rest = stackalloc char[12];
        var (theme, book) = (style.Theme, race.Incidents);
        var isLimits = race.Info.Sim == Sim.LeMansUltimate;
        var (points, limit) = isLimits ? (book.TrackLimitPoints, book.TrackLimitAt) : (book.Points < 0 ? float.NaN : book.Points, book.NextPenaltyAt < 0 ? float.NaN : book.NextPenaltyAt);
        if (float.IsNaN(points))
        {
            list.Text(cell, Format.Missing, style.Value, theme.Off, TextAlign.Right);
            return;
        }
        // LMU counts in quarters.
        static ReadOnlySpan<char> Write(Span<char> buffer, float value) => Format.Number(buffer, value, value % 1 == 0 ? 0 : value * 2 % 1 == 0 ? 1 : 2);
        var text = Write(first, points);
        if (float.IsNaN(limit))
        {
            list.Text(cell, text, style.ValueBold, theme.Key, TextAlign.Right);
            return;
        }
        var end = Format.Line(rest, $"/{Write(number, limit)}");
        if (limit - points <= (isLimits ? IncidentBook.OneCut : IncidentBook.OneContact))
        {
            var width = Math.Min(cell.Width, (int)(style.ValueBold.Measure(text) + style.ValueBold.Measure(end)) + (2 * style.Unit));
            TableParts.Plate(list, style, cell with { X = cell.Right - width, Width = width }, Format.Line(number, $"{text}{end}"), theme.Critical, Rgba.White);
            return;
        }
        var isClose = points >= limit * Close;
        TableParts.Pair(list, style, cell, text, end, isClose ? theme.Caution : theme.Key, TextAlign.Right);
        var (height, line) = (Math.Max(2, style.Unit / 2), OverlayStyle.Middle(cell, style.ValueHeight));
        // In the smallest letters it would touch them.
        var track = new Box(cell.X, Math.Max(line.Bottom - (2 * height), line.Bottom - ((line.Height - style.Value.CapHeight) / 2) + 1), cell.Width, height);
        list.Fill(track, theme.Line);
        list.Fill(track with { Width = (int)(track.Width * Math.Clamp(points / limit, 0, 1)) }, isClose ? theme.Caution : theme.Label);
    }
}
