using System.IO.Compression;
using System.Text;

namespace Wsr.Core.Tests;

/// <summary>Writes small PDFs for the tests, sound ones and broken ones.</summary>
internal sealed class ManualsPdfMaker
{
    private readonly List<byte> _file = [];

    public ManualsPdfMaker() => Raw("%PDF-1.7\n");

    public ManualsPdfMaker Raw(string text)
    {
        _file.AddRange(Encoding.Latin1.GetBytes(text));
        return this;
    }

    public ManualsPdfMaker Object(int number, string content) => Raw($"{number} 0 obj\n{content}\nendobj\n");

    public ManualsPdfMaker Stream(int number, string facts, string content, bool packed = true) => Stream(number, facts, Encoding.Latin1.GetBytes(content), packed);

    public ManualsPdfMaker Stream(int number, string facts, byte[] content, bool packed = true)
    {
        var bytes = packed ? Pack(content) : content;
        Raw($"{number} 0 obj\n<< {facts} /Length {bytes.Length}{(packed ? " /Filter /FlateDecode" : "")} >>\nstream\r\n");
        _file.AddRange(bytes);
        return Raw("\nendstream\nendobj\n");
    }

    public byte[] Done() => [.. _file];

    /// <summary>Catalog, pages and one plain font "/F1" whose letters are all half as wide as they are high. Page n has the number 100 + n, its commands 200 + n.</summary>
    public ManualsPdfMaker Pages(params ReadOnlySpan<string> pages)
    {
        Object(1, "<< /Type /Catalog /Pages 2 0 R >>")
            .Object(3, $"<< /Type /Font /Subtype /TrueType /Encoding /WinAnsiEncoding /FirstChar 32 /Widths [{string.Concat(Enumerable.Repeat("500 ", 224))}] >>");
        Object(2, $"<< /Type /Pages /Count {pages.Length} /Resources << /Font << /F1 3 0 R >> >> /Kids [{string.Join(' ', Enumerable.Range(100, pages.Length).Select(number => $"{number} 0 R"))}] >>");
        for (var i = 0; i < pages.Length; i++) Object(100 + i, $"<< /Type /Page /Parent 2 0 R /Contents {200 + i} 0 R >>").Stream(200 + i, "", pages[i]);
        return this;
    }

    /// <summary>The commands that draw a line of text at a place.</summary>
    public static string Line(float x, float y, string text, float size = 8) => $"BT /F1 {size} Tf 1 0 0 1 {x} {y} Tm ({text}) Tj ET\n";

    /// <summary>Lines below each other.</summary>
    public static string Lines(float x, float y, params ReadOnlySpan<string> texts)
    {
        var commands = new StringBuilder();
        foreach (var text in texts)
        {
            commands.Append(Line(x, y, text));
            y -= 12;
        }
        return commands.ToString();
    }

    public static byte[] Pack(byte[] content)
    {
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Fastest)) zip.Write(content);
        return packed.ToArray();
    }
}
