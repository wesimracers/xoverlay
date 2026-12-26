using System.Text;
using Wsr.Core.Util;

namespace Wsr.Core.Manuals;

/// <summary>How reading ended. The numbers are also the exit codes of the separate process.</summary>
public enum PdfOutcome { Good, NoText, Locked, NotPdf, TooHeavy, Failed }

/// <summary>
/// The text of a PDF: what is needed to read car manuals, not a complete PDF reader. Text columns come one after the other,
/// cells of a table with a tab between them, "\n" ends a line and "\f" a page.
/// </summary>
/// <param name="Pages">Pages in the file; those that could not be read are empty.</param>
public sealed record PdfText(string Text, int Pages, PdfOutcome Outcome)
{
    /// <summary>One page has to have that many. A scanned manual has nothing but page numbers, or the name of a web page stamped on each picture.</summary>
    private const int LeastLetters = 100;
    /// <summary>A book of a thousand pages.</summary>
    private const int MostText = 5_000_000;

    /// <summary>For the user, empty when all is well.</summary>
    public static string ProblemOf(PdfOutcome outcome) => outcome switch
    {
        PdfOutcome.Good => "",
        PdfOutcome.NoText => "This PDF has no readable text.",
        PdfOutcome.Locked => "This PDF is locked by its maker, so its text cannot be read.",
        PdfOutcome.NotPdf => "This file is not a PDF.",
        PdfOutcome.TooHeavy => "This PDF is far larger than a car manual, so it is not read.",
        _ => "This PDF could not be read.",
    };

    /// <summary>
    /// "wesimracers.exe --read-manual in.pdf out.txt": runs as a short process of its own, so that all memory comes back and
    /// a harmful file can hurt nobody. Writes the text and returns the outcome as exit code.
    /// </summary>
    public static int Run(string pdf, string text)
    {
        // Never in the way of the game.
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        try
        {
            if (new FileInfo(pdf).Length > PdfLimits.LargestFile) return (int)PdfOutcome.TooHeavy;
            var read = Read(File.ReadAllBytes(pdf));
            if (read.Outcome == PdfOutcome.Good) SafeFile.Write(Path.GetFullPath(text), Encoding.UTF8.GetBytes(read.Text), keepOld: false);
            return (int)read.Outcome;
        }
        catch (Exception)
        {
            // The one who started this process hears it from the exit code.
            return (int)PdfOutcome.Failed;
        }
    }

    /// <summary>Never throws because of what is in the file.</summary>
    public static PdfText Read(byte[] file) => Read(file, new PdfLimits());

    internal static PdfText Read(byte[] file, PdfLimits limits)
    {
        // Some programs put a few lines of their own before it.
        if (file.AsSpan(0, Math.Min(1024, file.Length)).IndexOf("%PDF-"u8) < 0) return new PdfText("", 0, PdfOutcome.NotPdf);
        var (text, pages, isText) = (new StringBuilder(), 0, false);
        try
        {
            var pdf = new PdfFile(file, limits);
            if (pdf.IsLocked) return new PdfText("", 0, PdfOutcome.Locked);
            var letters = new PdfLetters(pdf, limits);
            foreach (var page in pdf.Pages())
            {
                pages++;
                letters.Read(page);
                isText |= letters.Letters.Count >= LeastLetters;
                PageLayout.Write(letters.Letters, text, limits);
                text.Append('\f');
                if (text.Length > MostText) throw new PdfTooHeavy();
            }
        }
        catch (PdfTooHeavy)
        {
            return new PdfText("", pages, PdfOutcome.TooHeavy);
        }
        return new PdfText(text.ToString(), pages, isText ? PdfOutcome.Good : PdfOutcome.NoText);
    }
}
