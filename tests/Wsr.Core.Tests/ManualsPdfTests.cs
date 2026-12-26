using System.Diagnostics;
using System.Text;
using Wsr.Core.Manuals;
using static Wsr.Core.Tests.ManualsPdfMaker;

namespace Wsr.Core.Tests;

public sealed class ManualsPdfTests
{
    private static readonly string[]
        LeftColumn = ["This is the first line of a longer text in the left", "column, and this is the second line of the same text.", "It ends here."],
        RightColumn = ["The right column begins as high as the left one but is", "another text, and nobody wants to read them mixed."];

    private static string TextOf(byte[] pdf) => PdfText.Read(pdf).Text;

    private static string TextOf(params ReadOnlySpan<string> pages) => TextOf(new ManualsPdfMaker().Pages(pages).Done());

    // ---- reading ----

    [Fact]
    public void Every_line_and_every_page_ends_where_it_does_on_paper() =>
        Assert.Equal("ANTI-ROLL BAR\nThe bar has 7 positions.\nMore is stiffer.\n\fThe second page.\n\f",
            TextOf(Line(36, 700, "ANTI-ROLL BAR", 14) + Lines(36, 680, "The bar has 7 positions.", "More is stiffer."), Line(36, 700, "The second page.")));

    [Fact]
    public void Text_columns_come_one_after_the_other() =>
        Assert.Equal(string.Join('\n', (string[])["ANTI-ROLL BAR", .. LeftColumn, .. RightColumn, "This line lies across both columns and ends them, here it is.", ""]) + "\f",
            TextOf(Line(36, 720, "ANTI-ROLL BAR", 14) + Lines(36, 700, LeftColumn) + Lines(310, 700, RightColumn) + Line(200, 600, "This line lies across both columns and ends them, here it is.")));

    [Fact]
    public void The_columns_of_the_next_section_wait_for_its_title() =>
        Assert.Equal(string.Join('\n', (string[])[.. LeftColumn, .. RightColumn, "REAR CORNERS", .. LeftColumn, .. RightColumn, ""]) + "\f",
            TextOf(Lines(36, 700, LeftColumn) + Lines(310, 700, RightColumn) + Line(36, 640, "REAR CORNERS", 14) + Lines(36, 600, LeftColumn) + Lines(310, 600, RightColumn)));

    [Fact]
    public void Columns_that_stand_close_together_are_not_mixed()
    {
        // The left lines end at 316 and 312, the right ones begin at 324: as much room as a letter is high. Browsers and scientific papers leave no more.
        string[] left = ["The front bar can be set from one to seven, and a higher number means", "stiffer. Try one click at a time and write down how the car feels in", "the middle of the corner."],
            right = ["The rear bar works the other way round, but nobody", "should turn both of them in one and the same run."];
        Assert.Equal(string.Join('\n', (string[])[.. left, .. right, ""]) + "\f", TextOf(Lines(40, 700, left) + Lines(324, 700, right)));
    }

    [Fact]
    public void A_table_is_read_row_by_row() =>
        Assert.Equal("Wing\tRear ride height\tLess than a hundred and sixty miles per hour at most\n+1\t+3.5 mm\tMore than a hundred and sixty miles per hour, or so\n-1\t-5.0 mm\tMuch more than that, on a very long straight indeed\n\f",
            TextOf(Lines(36, 700, "Wing", "+1", "-1") + Lines(100, 700, "Rear ride height", "+3.5 mm", "-5.0 mm")
                + Lines(200, 700, "Less than a hundred and sixty miles per hour at most", "More than a hundred and sixty miles per hour, or so", "Much more than that, on a very long straight indeed")));

    [Fact]
    public void A_small_table_below_the_columns_ends_them() =>
        Assert.Equal(string.Join('\n', (string[])[.. LeftColumn, .. RightColumn, "Speed\tDownforce", "Under 250 km/h\tHigh", "Over 270 km/h\tLow", ""]) + "\f",
            TextOf(Lines(36, 700, LeftColumn) + Lines(310, 700, RightColumn) + Lines(36, 600, "Speed", "Under 250 km/h", "Over 270 km/h") + Lines(310, 600, "Downforce", "High", "Low")));

    [Fact]
    public void A_space_counts_only_where_there_is_room_for_it() =>
        Assert.Equal("First gear is short\n\f", TextOf(Line(36, 700, "F", 10) + Line(41, 700, " ", 10) + Line(41, 700, "irst", 10) + Line(61, 700, " ", 10) + Line(66, 700, "gear", 10) + Line(86, 700, " ", 10) + Line(87, 700, "is short", 10)));

    [Fact]
    public void Letters_of_a_common_font_stand_together_even_when_the_file_does_not_say_how_wide_they_are()
    {
        // "Willing" and then "maps", every letter on its own place, as wide as in Helvetica.
        var (x, page) = (36f, "");
        foreach (var (letter, width) in (ReadOnlySpan<(char, float)>)[('W', 9.44f), ('i', 2.22f), ('l', 2.22f), ('l', 2.22f), ('i', 2.22f), ('n', 5.56f), ('g', 8.34f), ('m', 8.33f), ('a', 5.56f), ('p', 5.56f), ('s', 5)])
        {
            page += Line(x, 700, $"{letter}", 10);
            x += width;
        }
        Assert.Equal("Willing maps\n\f", TextOf(new ManualsPdfMaker().Pages(page).Object(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>").Done()));
    }

    [Fact]
    public void Small_shifts_between_letters_do_not_cut_a_word_and_large_ones_make_a_space() =>
        Assert.Equal("Traction control is on now\n\f", TextOf("BT /F1 10 Tf 36 700 Td [(T) 60 (raction) -300 (con) -20 (trol)] TJ ( is) Tj 2 Tw ( on now) Tj ET"));

    [Fact]
    public void Letters_set_apart_and_letters_printed_twice_are_still_one_word() =>
        Assert.Equal("DAMPERS HERE\nBold text is printed twice\n\f", TextOf("BT /F1 10 Tf 3 Tc 36 700 Td (DAMPERS HERE) Tj ET "
            + string.Concat("Bold text is printed twice".Select((letter, i) => Line(36 + (i * 5), 680, $"{letter}", 10) + Line(36.4f + (i * 5), 680, $"{letter}", 10)))));

    [Fact]
    public void Commands_that_move_scale_and_turn_the_paper_are_followed()
    {
        var pdf = new ManualsPdfMaker().Pages("q 2 0 0 2 0 0 cm BT /F1 5 Tf 12 TL 18 350 Td (First line of the text) Tj T* (second line of it) Tj (third line of it) ' ET Q "
            + "BT /F1 8 Tf 0 1 -1 0 20 100 Tm (along the edge) Tj ET q /X1 Do Q");
        // A form is a small page inside the page, here with its own font.
        pdf.Object(102, "<< /Font << /F9 3 0 R >> >>").Stream(50, "/Type /XObject /Subtype /Form /Matrix [1 0 0 1 100 0] /Resources 102 0 R", "BT /F9 8 Tf 0 600 Td (Text in a form) Tj ET");
        pdf.Object(2, "<< /Type /Pages /Resources << /Font << /F1 3 0 R >> /XObject << /X1 50 0 R >> >> /Kids [100 0 R] >>");
        Assert.Equal("First line of the text\nsecond line of it\nthird line of it\nText in a form\n\f", TextOf(pdf.Done()));

        var turned = new ManualsPdfMaker().Pages("BT /F1 8 Tf 0 1 -1 0 100 50 Tm (A page that lies on its side) Tj ET").Object(100, "<< /Type /Page /Contents 200 0 R /Rotate 90 >>");
        Assert.Equal("A page that lies on its side\n\f", TextOf(turned.Done()));
    }

    [Fact]
    public void A_font_that_numbers_its_letters_itself_is_understood()
    {
        const string map = "/CMapType 2 def 1 beginbfchar <0001> <00660066> endbfchar 2 beginbfrange <0010> <0029> <0061> <0040> <0041> [<00E9> <2013>] endbfrange endcmap";
        var pdf = new ManualsPdfMaker().Pages("BT /F2 10 Tf 36 700 Td <0022001E> Tj [<0013> -400 <00130010> 100 <0016>] TJ <004000410001> Tj ( \\000\\030\\000\\037\\000\\023) Tj ET")
            .Object(2, "<< /Type /Pages /Resources << /Font << /F2 4 0 R >> >> /Kids [100 0 R] >>")
            .Object(4, "<< /Type /Font /Subtype /Type0 /Encoding /Identity-H /ToUnicode 5 0 R /DescendantFonts [6 0 R] >>").Stream(5, "", map)
            .Object(6, "<< /Type /Font /Subtype /CIDFontType2 /DW 500 /W [16 [500 500 500] 19 41 500 64 [500 500 1000]] >>");
        Assert.StartsWith("sod dagé–ff", TextOf(pdf.Done()).Replace('\0', ' '), StringComparison.Ordinal);
    }

    [Fact]
    public void Letters_with_names_and_accents_arrive_as_they_are_read()
    {
        var pdf = new ManualsPdfMaker().Pages("BT /F1 10 Tf 36 700 Td (\\001nal set\\002up of the car, N\\374rburgring \\226 100\\260, 5 \\265m) Tj ET")
            .Object(3, "<< /Type /Font /Subtype /Type1 /Encoding << /BaseEncoding /WinAnsiEncoding /Differences [1 /fi /uni002D] >> >>");
        Assert.Equal("final set-up of the car, Nürburgring – 100°, 5 µm\n\f", TextOf(pdf.Done()));

        // Letters of the old Macintosh, and a font whose name is written in the long way.
        pdf = new ManualsPdfMaker().Pages("BT /F#2d1 10 Tf 36 700 Td (caf\\216 \\337at \\245 100\\241 \\331) Tj ET").Object(3, "<< /Type /Font /Subtype /TrueType /Encoding /MacRomanEncoding >>")
            .Object(2, "<< /Type /Pages /Resources << /Font << /F-1 3 0 R >> >> /Kids [100 0 R] >>");
        Assert.Equal("café flat • 100° Ÿ\n\f", TextOf(pdf.Done()));
    }

    [Fact]
    public void Objects_that_are_packed_together_are_found()
    {
        const string first = "<< /Type /Catalog /Pages 2 0 R >>", second = "<< /Type /Pages /Resources << /Font << /F1 3 0 R >> >> /Kids [4 0 R] >>", third = "<< /Type /Font /Subtype /Type1 >>";
        var numbers = $"1 0 2 {first.Length + 1} 3 {first.Length + second.Length + 2} ";
        var pdf = new ManualsPdfMaker().Stream(9, $"/Type /ObjStm /N 3 /First {numbers.Length}", $"{numbers}{first} {second} {third}")
            .Object(4, "<< /Type /Page /Contents 5 0 R >>").Stream(5, "", Line(36, 700, "Everything was packed together"));
        Assert.Equal("Everything was packed together\n\f", TextOf(pdf.Done()));
    }

    [Fact]
    public void A_page_that_is_written_in_plain_letters_is_unpacked()
    {
        // Five letters for four bytes, "z" for four times nothing: a well known library for PDFs still writes every page like this.
        const string text = "Even this page can be read by everybody, although it looks strange.";
        foreach (var length in (int[])[0, 1, 2, 3])
        {
            var pdf = new ManualsPdfMaker().Pages("").Object(200, $"<< /Filter [/ASCII85Decode /FlateDecode] >>\nstream\n{Letters85(Pack(Encoding.Latin1.GetBytes(Line(36, 700, text) + new string(' ', length))))}~>\nendstream");
            Assert.Equal(text + "\n\f", TextOf(pdf.Done()));
        }
        Assert.Equal("Four\n\f", TextOf(new ManualsPdfMaker().Pages("").Object(200, $"<< /Filter /A85 >>\nstream\n{Letters85([.. "BT /F1 9 Tf (Four) Tj ET"u8, 0, 0, 0, 0])}~>\nendstream").Done()));
    }

    private static string Letters85(byte[] bytes)
    {
        var letters = new StringBuilder();
        for (var i = 0; i < bytes.Length; i += 4)
        {
            var count = Math.Min(4, bytes.Length - i);
            var (value, five) = (0u, new char[5]);
            for (var k = 0; k < 4; k++) value = (value << 8) | (k < count ? bytes[i + k] : 0u);
            for (var k = 4; k >= 0; k--, value /= 85) five[k] = (char)('!' + (value % 85));
            letters.Append(count == 4 && five.AsSpan().IndexOfAnyExcept('!') < 0 ? "z" : new string(five, 0, count + 1)).Append(i % 60 == 0 ? "\n" : "");
        }
        return letters.ToString();
    }

    [Fact]
    public void A_later_version_of_an_object_replaces_the_first()
    {
        var pdf = new ManualsPdfMaker().Pages(Line(36, 700, "Position 5 is the stiffest one")).Stream(200, "", Line(36, 700, "Position 7 is the stiffest one"));
        Assert.Equal("Position 7 is the stiffest one\n\f", TextOf(pdf.Done()));
    }

    // ---- broken and hostile files ----

    [Fact]
    public void A_file_that_was_cut_off_still_shows_the_pages_that_have_arrived()
    {
        var whole = new ManualsPdfMaker().Pages(Line(36, 700, "The first page is complete here"), Line(36, 700, "The second page never arrived")).Done();
        var cut = whole.AsSpan(0, whole.AsSpan().LastIndexOf("stream\r\n"u8) + 10).ToArray();
        Assert.StartsWith("The first page is complete here\n\f", TextOf(cut), StringComparison.Ordinal);
    }

    [Fact]
    public void Without_the_list_of_pages_they_come_in_the_order_of_the_file()
    {
        var pdf = new ManualsPdfMaker().Pages(Line(36, 700, "One page and nobody knows of it")).Object(1, "<< /Type /Catalog /Pages 77 0 R >>")
            .Object(100, "<< /Type /Page /Contents 200 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
        Assert.Equal("One page and nobody knows of it\n\f", TextOf(pdf.Done()));
    }

    [Fact]
    public void A_wrong_length_and_a_damaged_end_cost_only_what_is_damaged()
    {
        var packed = Pack(Encoding.Latin1.GetBytes(Line(36, 700, "Most of this page can be read") + string.Concat(Enumerable.Range(0, 400).Select(i => $"{i * 7919 % 1000} {i} m\n"))));
        packed.AsSpan(packed.Length / 2).Fill(0xFF);
        var pdf = new ManualsPdfMaker().Pages("").Raw("200 0 obj\n<< /Length 99999999 /Filter /FlateDecode >>\nstream\n").Raw(Encoding.Latin1.GetString(packed)).Raw("\nendstream\nendobj\n");
        Assert.Equal("Most of this page can be read\n\f", TextOf(pdf.Done()));
    }

    [Fact]
    public void What_cannot_be_read_is_said_in_one_plain_sentence()
    {
        Assert.Equal(PdfOutcome.NotPdf, PdfText.Read("<!DOCTYPE html><title>Log in</title>"u8.ToArray()).Outcome);
        Assert.Equal(PdfOutcome.NotPdf, PdfText.Read([]).Outcome);
        // Scanned pages are pictures, perhaps with a page number or a stamp under them.
        Assert.Equal(PdfOutcome.NoText, PdfText.Read(new ManualsPdfMaker().Pages(Line(300, 20, "- 1 -"), Line(100, 20, "Downloaded from a page with many manuals"), "q 600 0 0 800 0 0 cm /Im1 Do Q").Done()).Outcome);
        Assert.Equal(PdfOutcome.Good, PdfText.Read(new ManualsPdfMaker().Pages(Lines(36, 700, LeftColumn), "q 600 0 0 800 0 0 cm /Im1 Do Q").Done()).Outcome);
        Assert.Equal("This PDF has no readable text.", PdfText.ProblemOf(PdfOutcome.NoText));
        Assert.Equal(PdfOutcome.Locked, PdfText.Read(new ManualsPdfMaker().Pages(Line(36, 700, "\x1b\x7f\x02")).Raw("trailer << /Root 1 0 R /Encrypt 8 0 R >>").Done()).Outcome);
        Assert.Equal("", PdfText.ProblemOf(PdfOutcome.Good));
        Assert.All(Enum.GetValues<PdfOutcome>().Skip(1), outcome => Assert.EndsWith(".", PdfText.ProblemOf(outcome), StringComparison.Ordinal));
    }

    public static TheoryData<string> Traps => ["bomb", "form in itself", "pages in a circle", "deep lists", "open list", "huge font", "address in a circle", "all letters at one place", "remarks without end"];

    [Theory]
    [MemberData(nameof(Traps))]
    public void A_harmful_file_costs_neither_time_nor_memory(string trap)
    {
        var good = Line(36, 700, "There is a little text on this page too");
        var pdf = new ManualsPdfMaker();
        switch (trap)
        {
            case "bomb":
                // 8 MB of nothing in 8 KB, and that a thousand times over.
                pdf.Pages(good).Stream(200, "", new byte[8 << 20]).Object(100, $"<< /Type /Page /Contents [{string.Join(' ', Enumerable.Repeat("200 0 R", 1000))}] >>");
                break;
            case "form in itself":
                pdf.Pages(good + string.Concat(Enumerable.Repeat("/X Do ", 50))).Object(2, "<< /Type /Pages /Resources 7 0 R /Kids [100 0 R] >>")
                    .Object(7, "<< /Font << /F1 3 0 R >> /XObject << /X 8 0 R >> >>").Stream(8, "/Subtype /Form", string.Concat(Enumerable.Repeat("/X Do ", 1000)));
                break;
            case "pages in a circle": pdf.Pages(good).Object(2, "<< /Type /Pages /Resources << /Font << /F1 3 0 R >> >> /Kids [100 0 R 2 0 R 100 0 R 2 0 R] >>"); break;
            case "deep lists": pdf.Pages(good).Object(50, new string('[', 200_000)).Object(51, string.Concat(Enumerable.Repeat("<</A", 100_000))); break;
            case "open list": pdf.Pages(good).Raw("50 0 obj [ 1 2 3 (never closed").Raw(new string('(', 100_000)); break;
            case "huge font":
                pdf.Pages(good).Object(3, "<< /Type /Font /Subtype /Type0 /ToUnicode 5 0 R /DescendantFonts [<< /W [" + string.Concat(Enumerable.Repeat("0 65535 500 ", 1000)) + "] >>] >>")
                    .Stream(5, "", "9 beginbfrange " + string.Concat(Enumerable.Repeat("<0000> <FFFF> <0041> ", 1000)) + "endbfrange");
                break;
            case "address in a circle": pdf.Pages(good).Object(50, "51 0 R").Object(51, "50 0 R").Object(100, "<< /Type /Page /Contents 200 0 R /Rotate 50 0 R >>"); break;
            case "all letters at one place": pdf.Pages(string.Concat(Enumerable.Repeat(good, 2500))); break;
            // After "%" everything up to the next line is a remark. Here there is no next line, and 50,000 objects before it.
            case "remarks without end": pdf.Pages(good).Raw(string.Concat(Enumerable.Repeat("50 0 obj<<>>%", 50_000))).Raw(new string('x', 20_000_000)); break;
        }
        var (time, outcome) = (Stopwatch.StartNew(), default(PdfOutcome));
        // A twentieth of the real limits, so that the test is quick. Only the memory of this thread counts: other tests run at the same time.
        var megabytes = Garbage.Of(() => outcome = PdfText.Read(pdf.Done(), new PdfLimits(mostWork: 20_000_000, mostValues: 150_000)).Outcome) >> 20;
        Assert.True(outcome is PdfOutcome.NoText or PdfOutcome.Good or PdfOutcome.TooHeavy, $"{outcome}");
        Assert.True(megabytes < 200 && time.Elapsed.TotalSeconds < 20, $"{time.Elapsed}, {megabytes} MB");
    }

    [Fact]
    public void Random_damage_never_ends_in_a_crash()
    {
        var sound = new ManualsPdfMaker().Pages(Line(36, 700, "ANTI-ROLL BAR", 14) + Lines(36, 680, LeftColumn) + Lines(310, 680, RightColumn)).Done();
        // Not packed, so that the damage hits the commands and not only the packing.
        var open = new ManualsPdfMaker().Pages("").Stream(200, "", Lines(36, 680, LeftColumn) + Lines(310, 680, RightColumn) + "[(a) 3 (b)] TJ << /A [1 0 R] >> BDC BI /W 1 ID x EI", packed: false).Done();
        var random = new Random(7);
        for (var round = 0; round < 1500; round++)
        {
            var damaged = (byte[])(round % 2 == 0 ? sound : open).Clone();
            for (var i = random.Next(1, 40); i > 0; i--) damaged[random.Next(9, damaged.Length)] = (byte)random.Next(256);
            Assert.True(Enum.IsDefined(PdfText.Read(damaged.AsSpan(0, random.Next(10, damaged.Length)).ToArray()).Outcome));
        }
    }

    // ---- the separate process ----

    [Fact]
    public void The_reading_process_leaves_a_text_only_when_there_is_one()
    {
        var folder = Directory.CreateTempSubdirectory("wsr-pdf").FullName;
        try
        {
            var (pdf, text) = (Path.Combine(folder, "in.pdf"), Path.Combine(folder, "out.txt"));
            Assert.Equal((int)PdfOutcome.Failed, PdfText.Run(pdf, text));
            File.WriteAllText(pdf, "no pdf");
            Assert.Equal((int)PdfOutcome.NotPdf, PdfText.Run(pdf, text));
            Assert.False(File.Exists(text));
            File.WriteAllBytes(pdf, new ManualsPdfMaker().Pages(Lines(36, 700, LeftColumn)).Done());
            Assert.Equal((int)PdfOutcome.Good, PdfText.Run(pdf, text));
            Assert.Equal(string.Join('\n', LeftColumn) + "\n\f", File.ReadAllText(text));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
