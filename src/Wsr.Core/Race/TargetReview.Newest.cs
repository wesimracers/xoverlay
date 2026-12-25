namespace Wsr.Core.Race;

/// <summary>What the newest lap has lost, and where.</summary>
internal static partial class TargetReview
{
    /// <summary>So many of his last passes say how he takes a corner at the moment. One alone may have been bad luck.</summary>
    private const int Lately = 3;
    /// <summary>What spoils a pass here. Whoever races has somebody near him on nearly every lap: only one who is in his way counts.</summary>
    private const TraceMarks SpoiledHere = TraceMarks.HeldUp | TraceMarks.OffTrack | TraceMarks.Pits;

    /// <summary>
    /// Each corner against the quickest pass that is known. Nearly every pass loses something to that, so whoever speaks of it has to choose what is worth a word; in return
    /// there is an answer from the second lap on, and after his best lap too.
    /// </summary>
    /// <param name="others">Laps that count on this road: the target and his own best one.</param>
    /// <param name="drives">His laps, oldest first.</param>
    public static TargetLosses Losses(IEnumerable<TargetLap> others, IReadOnlyList<TargetDrive> drives, IReadOnlyList<Corner> corners, IReadOnlyList<float> cuts)
    {
        // On a road that has just become wetter or drier a lap says nothing, and nothing can be said of it.
        const LapMarks unlike = LapMarks.Slow | LapMarks.TrackChanged;
        if (drives is not [.., var newest]) return TargetLosses.None;
        TargetDrive[] alike = [.. drives.Where(drive => AreAlike(drive.Record, newest.Record))];
        (TargetLap Lap, CornerPass?[] Passes, TargetDrive? Drive)[] quick =
        [
            .. others.Where(lap => lap != newest.Lap).Select(lap => lap.InSteps(newest.Lap.Steps)).Select(lap => (lap, PassesOf(lap, null, corners, cuts), (TargetDrive?)null)),
            .. alike.Where(drive => drive != newest && (drive.Record.Marks & unlike) == 0).Select(drive => (drive.Lap, drive.Passes, drive)),
        ];
        if (quick.Length == 0 || (newest.Record.Marks & LapMarks.TrackChanged) != 0) return new TargetLosses(newest.Record.Number, []);
        var whole = quick.MinBy(one => one.Lap.Time);
        var (lately, alone, about) = (new List<Found>(), new List<Found>(), new List<(TargetLap Against, bool Spoiled)>());
        foreach (var section in Divide(whole.Lap, [newest], corners, cuts, whole.Passes))
        {
            if (newest.Passes[section.Index] is null || SecondsWith(SpoiledHere & ~TraceMarks.OffTrack, newest, section) > Spoils) continue;
            var best = quick.Where(one => one.Passes[section.Index] is not null && (one.Drive is null || IsClean(one.Drive, section))).OrderBy(one => Takes(one.Lap, section.From, section.Until)).FirstOrDefault();
            if (best.Lap is null) continue;
            var (at, spoiled) = (section with { His = best.Passes[section.Index]! }, !IsClean(newest, section));
            TargetDrive[] last = spoiled ? [newest] : [.. alike.Where(drive => drive.Lap != best.Lap && drive.Passes[section.Index] is not null && IsClean(drive, section)).TakeLast(Lately)];
            lately.Add(One(best.Lap, at, last));
            alone.Add(One(best.Lap, at, [newest]));
            about.Add((best.Lap, spoiled));
        }
        if (lately.Count == 0) return new TargetLosses(newest.Record.Number, []);
        var now = Judged(alone, out _);
        return new TargetLosses(newest.Record.Number, [.. Judged(lately, out _).Select((usual, i) => new TargetLoss(AsOne(usual, now[i]), now[i].Worth, about[i].Against, newest.Lap, about[i].Spoiled))]);
    }

    /// <summary>A reason is one when he does it lately and on this lap too, and nobody is asked for more than what this lap still needs: he may have found half of it already.</summary>
    private static TargetCorner AsOne(TargetCorner lately, TargetCorner now) => lately with
    {
        Cause = lately.Cause == now.Cause ? now.Cause : TargetCause.None, BrakesLater = Math.Min(lately.BrakesLater, now.BrakesLater), LiftsLater = Math.Min(lately.LiftsLater, now.LiftsLater),
        SlowestFaster = Math.Min(lately.SlowestFaster, now.SlowestFaster), ThrottleEarlier = Math.Min(lately.ThrottleEarlier, now.ThrottleEarlier), RollsLess = Math.Min(lately.RollsLess, now.RollsLess),
    };

    private static bool IsClean(TargetDrive drive, Section section) => SecondsWith(SpoiledHere, drive, section) <= Spoils;
}
