namespace Wsr.Engineer.Workshop;

/// <summary>
/// Lays a change over a newer version of the same file: what only one side has changed is taken from that side. Where both have changed the same lines nobody can know without reading
/// it, and an AI has to.
/// </summary>
internal static class LineMerge
{
    /// <summary>Lines of both files multiplied, without what they have in common at both ends. Beyond that the work would take seconds and much memory.</summary>
    private const long Most = 25_000_000;

    /// <param name="before">The file as it was when the change was made, <paramref name="mine"/> as it was after that, <paramref name="theirs"/> as it is in the newer version.</param>
    /// <returns>Null when they do not go together.</returns>
    public static string? Of(string before, string mine, string theirs)
    {
        if (before == theirs || mine == theirs) return mine;
        var (old, my, their) = (before.Split('\n'), mine.Split('\n'), theirs.Split('\n'));
        if (Same(old, my) is not { } inMine || Same(old, their) is not { } inTheirs) return null;
        var merged = new List<string>(their.Length + 20);
        for (var (o, m, t) = (0, 0, 0); ;)
        {
            // The next line that all three have. Before it each has something of its own.
            var next = o;
            while (next < old.Length && (inMine[next] < 0 || inTheirs[next] < 0)) next++;
            var (upToMine, upToTheirs) = next < old.Length ? (inMine[next], inTheirs[next]) : (my.Length, their.Length);
            Span<string> was = old.AsSpan(o, next - o), isMine = my.AsSpan(m, upToMine - m), isTheirs = their.AsSpan(t, upToTheirs - t);
            if (was.SequenceEqual(isMine) || isMine.SequenceEqual(isTheirs)) merged.AddRange(isTheirs);
            else if (was.SequenceEqual(isTheirs)) merged.AddRange(isMine);
            else return null;
            if (next == old.Length) return string.Join('\n', merged);
            merged.Add(their[upToTheirs]);
            (o, m, t) = (next + 1, upToMine + 1, upToTheirs + 1);
        }
    }

    /// <summary>For every line of the first where it stands in the second, -1 = nowhere. As many as possible, in their order.</summary>
    private static int[]? Same(string[] a, string[] b)
    {
        var place = new int[a.Length];
        Array.Fill(place, -1);
        var (head, tail) = (0, 0);
        while (head < a.Length && head < b.Length && a[head] == b[head]) place[head] = head++;
        while (tail < a.Length - head && tail < b.Length - head && a[^(tail + 1)] == b[^(tail + 1)]) place[a.Length - 1 - tail] = b.Length - 1 - tail++;
        var (rows, columns) = (a.Length - head - tail, b.Length - head - tail);
        if ((long)rows * columns > Most) return null;
        // How many lines are the same from here to the end.
        var same = new int[rows + 1, columns + 1];
        for (var i = rows - 1; i >= 0; i--)
            for (var j = columns - 1; j >= 0; j--) same[i, j] = a[head + i] == b[head + j] ? same[i + 1, j + 1] + 1 : Math.Max(same[i + 1, j], same[i, j + 1]);
        for (var (i, j) = (0, 0); i < rows && j < columns;)
        {
            if (a[head + i] == b[head + j]) place[head + i++] = head + j++;
            else if (same[i + 1, j] >= same[i, j + 1]) i++;
            else j++;
        }
        return place;
    }
}
