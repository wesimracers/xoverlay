using System.Text;

namespace Wsr.Core.Manuals;

/// <summary>
/// Turns the letters of a page into lines as a person reads them: columns of text one after the other, tables row by row with
/// a tab between their cells.
/// </summary>
internal static class PageLayout
{
    /// <summary>In sizes of the letters: how far apart two of them may stand in height to be on one line, to be one word, to be one piece of text.</summary>
    private const float SameLine = 0.35f, WordGap = 0.16f, PieceGap = 1.5f;
    /// <summary>Less room is enough when the letter to the right was not drawn next, but after other lines: then it belongs to another column.</summary>
    private const float ColumnGap = 0.8f;
    /// <summary>With a space in between, less room is enough. None at all is too little: some programs print a space under every letter that begins a new piece.</summary>
    private const float SpaceGap = 0.05f;
    /// <summary>In sizes of the letters: a piece as wide as this is a line of a text, not a label. Some lines in each column have to be.</summary>
    private const float LongLine = 18;
    /// <summary>Lines of a text are at least that wide, compared with the widest one.</summary>
    private const float FilledLine = 0.7f;
    private const int LeastLongLines = 2;
    /// <summary>Compared with the text around it: a title of a new section, over all columns.</summary>
    private const float TitleSize = 1.3f;

    /// <summary>Letters without a wide gap between them.</summary>
    private readonly record struct Piece(float Left, float Right, float Size, string Text)
    {
        public bool IsLong => Right - Left > Size * LongLine;
    }

    private sealed record Row(float Y, List<Piece> Pieces);

    /// <summary>Adds the page to the text, a line break after each line.</summary>
    public static void Write(List<PdfLetter> letters, StringBuilder text, PdfLimits limits)
    {
        letters.Sort(static (a, b) => b.Y.CompareTo(a.Y));
        var rows = new List<Row>();
        for (var from = 0; from < letters.Count;)
        {
            var to = from + 1;
            while (to < letters.Count && letters[from].Y - letters[to].Y < Math.Max(1, Math.Max(letters[from].Size, letters[to].Size) * SameLine)) to++;
            if (Pieces(letters.GetRange(from, to - from)) is { Count: > 0 } pieces) rows.Add(new Row(letters[from].Y, pieces));
            from = to;
        }
        Write(rows, text, limits);
    }

    private static void Write(List<Row> rows, StringBuilder text, PdfLimits limits)
    {
        var second = SecondColumn(rows, limits);
        for (var from = 0; from < rows.Count;)
        {
            // Columns go down to the next line that lies across them.
            var to = from;
            while (to < rows.Count && !IsAcross(rows, to, second)) to++;
            // Or down to a small table: cells side by side that do not fill the columns, more than once.
            var (table, widest) = (to, rows.Skip(from).Take(to - from).SelectMany(row => row.Pieces).Select(piece => piece.Right - piece.Left).DefaultIfEmpty().Max());
            while (table > from && rows[table - 1].Pieces is { Count: > 1 } cells && cells.TrueForAll(cell => cell.Right - cell.Left < widest * FilledLine)) table--;
            if (to - table > 1 && table > from) to = table;
            var (left, right) = (Part(rows, from, to, piece => piece.Left < second), Part(rows, from, to, piece => piece.Left >= second));
            if (IsText(left) && IsText(right))
            {
                Write(left, text, limits);
                Write(right, text, limits);
                from = to;
            }
            else
                for (to = Math.Max(to, from + 1); from < to; from++) text.AppendJoin('\t', rows[from].Pieces.Select(piece => piece.Text)).Append('\n');
        }
    }

    /// <summary>Where the lines of another column begin: many long lines start at the same place, and others end before it. NaN = there is only one column.</summary>
    private static float SecondColumn(List<Row> rows, PdfLimits limits)
    {
        var lines = rows.SelectMany(row => row.Pieces).Where(piece => piece.IsLong).ToList();
        limits.Spend((long)lines.Count * lines.Count);
        var (best, most) = (float.NaN, LeastLongLines - 1);
        foreach (var line in lines)
        {
            var start = line.Left - (line.Size / 2);
            var beginning = lines.Count(other => Math.Abs(other.Left - line.Left) < line.Size / 2);
            if (beginning > most && lines.Count(other => other.Right < start) >= LeastLongLines) (best, most) = (start, beginning);
        }
        return best;
    }

    private static bool IsAcross(List<Row> rows, int at, float second)
    {
        if (rows[at].Pieces.Exists(piece => piece.Left < second && piece.Right > second)) return true;
        // The title of a section is short but stands alone.
        var size = rows[at].Pieces[0].Size;
        return rows[at].Pieces.Count == 1 && IsApart(at - 1) && IsApart(at + 1);

        bool IsApart(int other) => other < 0 || other >= rows.Count || (Math.Abs(rows[at].Y - rows[other].Y) > size && size > rows[other].Pieces[0].Size * TitleSize);
    }

    private static List<Row> Part(List<Row> rows, int from, int to, Predicate<Piece> isIn)
    {
        var part = new List<Row>(to - from);
        for (var i = from; i < to; i++)
            if (rows[i].Pieces.FindAll(isIn) is { Count: > 0 } pieces) part.Add(rows[i] with { Pieces = pieces });
        return part;
    }

    private static bool IsText(List<Row> rows)
    {
        var lines = rows.Count(row => row.Pieces.Exists(piece => piece.IsLong));
        return lines >= LeastLongLines && lines * 3 > rows.Count;
    }

    private static List<Piece> Pieces(List<PdfLetter> letters)
    {
        letters.Sort(static (a, b) => a.X.CompareTo(b.X));
        // Headings are often set with space between the letters: what is usual in this line is no gap.
        var gaps = new List<float>(letters.Count);
        for (var i = 1; i < letters.Count; i++)
            if (letters[i].Text != " " && letters[i].X - letters[i - 1].X - letters[i - 1].Width is var gap && gap < letters[i].Size * PieceGap) gaps.Add(gap);
        gaps.Sort();
        var usual = gaps.Count == 0 ? 0 : Math.Max(0, gaps[gaps.Count / 2]);

        var pieces = new List<Piece>();
        var piece = new StringBuilder();
        var (left, right, last, isAfterSpace) = (0f, float.NaN, default(PdfLetter), false);
        foreach (var letter in letters)
        {
            // Bold letters are sometimes made by printing them twice.
            if (letter.Text == " ") isAfterSpace = true;
            if (letter.Text == " " || (letter.Text == last.Text && letter.X - last.X < letter.Size * 0.15f)) continue;
            var gap = letter.X - right - usual;
            if (gap > letter.Size * (letter.Order - last.Order is > 0 and < 4 ? PieceGap : ColumnGap)) Finish();
            if (piece.Length == 0) left = letter.X;
            else if (gap > letter.Size * (isAfterSpace ? SpaceGap : WordGap)) piece.Append(' ');
            piece.Append(letter.Text);
            (right, last, isAfterSpace) = (letter.X + letter.Width, letter, false);
        }
        Finish();
        return pieces;

        void Finish()
        {
            if (piece.Length > 0) pieces.Add(new Piece(left, right, last.Size, piece.ToString()));
            piece.Clear();
        }
    }
}
