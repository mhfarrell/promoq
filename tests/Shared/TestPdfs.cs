using System.Text;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace ProMoq.Tests.Shared;

/// <summary>Test PDFs built in code (no binary fixtures in the repo). ASCII text only: the built-in font is WinAnsi.</summary>
public static class TestPdfs
{
    private const double FontSize = 11;
    private const double LineHeight = 14;
    private const int CharsPerLine = 90;

    /// <summary>One page per entry; each page is a list of paragraphs, wrapped into lines with a gap between them.</summary>
    public static byte[] WithParagraphs(params string[][] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var paragraphs in pages)
        {
            var page = builder.AddPage(PageSize.A4);
            var y = 800.0;
            foreach (var paragraph in paragraphs)
            {
                foreach (var line in Wrap(paragraph))
                {
                    page.AddText(line, FontSize, new PdfPoint(40, y), font);
                    y -= LineHeight;
                }

                y -= LineHeight * 2; // A clear gap marks a new paragraph.
            }
        }

        return builder.Build();
    }

    /// <summary>One page per entry, each holding one paragraph.</summary>
    public static byte[] WithPages(params string[] pageTexts) =>
        WithParagraphs(pageTexts.Select(text => new[] { text }).ToArray());

    /// <summary>Pages with a drawing but no text, like a scan without OCR.</summary>
    public static byte[] WithoutText(int pageCount)
    {
        var builder = new PdfDocumentBuilder();
        for (var i = 0; i < pageCount; i++)
        {
            builder.AddPage(PageSize.A4).DrawRectangle(new PdfPoint(50, 50), 200, 300);
        }

        return builder.Build();
    }

    /// <summary>Starts with <c>%PDF-</c> but has no structure behind it.</summary>
    public static byte[] Damaged() =>
        Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<< /Type /Catalog /Pages 9 0 R\nthis file stops here\n");

    /// <summary>
    /// A PDF whose trailer names a standard security handler with passwords nobody knows. PdfDocumentBuilder can't
    /// encrypt, so it's written by hand.
    /// </summary>
    public static byte[] Encrypted()
    {
        var ownerHash = new string('a', 64);
        var userHash = new string('b', 64);
        var fileId = new string('0', 32);
        var pdf = $"""
            %PDF-1.4
            1 0 obj
            << /Type /Catalog /Pages 2 0 R >>
            endobj
            2 0 obj
            << /Type /Pages /Kids [3 0 R] /Count 1 >>
            endobj
            3 0 obj
            << /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>
            endobj
            4 0 obj
            << /Filter /Standard /V 1 /R 2 /O <{ownerHash}> /U <{userHash}> /P -4 >>
            endobj
            trailer
            << /Size 5 /Root 1 0 R /Encrypt 4 0 R /ID [<{fileId}> <{fileId}>] >>
            %%EOF

            """;
        return Encoding.ASCII.GetBytes(pdf);
    }

    /// <summary>
    /// <paramref name="pageTexts"/> as pages of text, except page <paramref name="damagedPage"/> (1-based), whose content
    /// stream claims hex encoding but holds bytes that aren't hex. The file itself opens; only that page fails to parse.
    /// Written by hand, because PdfDocumentBuilder only writes valid streams.
    /// </summary>
    public static byte[] WithDamagedPage(int damagedPage, params string[] pageTexts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(damagedPage, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(damagedPage, pageTexts.Length);

        // Objects: 1 catalog, 2 pages, 3 font, then a page and its content stream per page.
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes(
                $"<< /Type /Pages /Kids [{string.Join(' ', pageTexts.Select((_, i) => $"{4 + (2 * i)} 0 R"))}] /Count {pageTexts.Length} >>"),
            Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
        };

        for (var i = 0; i < pageTexts.Length; i++)
        {
            var contentId = 5 + (2 * i);
            objects.Add(Encoding.ASCII.GetBytes(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {contentId} 0 R >>"));

            if (i + 1 == damagedPage)
            {
                // PdfPig's lenient parsing shrugs off bad Flate data (the page reads as empty), but bad hex throws.
                var garbage = Encoding.ASCII.GetBytes("zzzz this is not hex");
                objects.Add(Stream($"/Length {garbage.Length} /Filter /ASCIIHexDecode", garbage));
            }
            else
            {
                var lines = Wrap(pageTexts[i]).Select((line, n) =>
                    $"BT /F1 {FontSize} Tf 40 {800 - (n * LineHeight)} Td ({line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")}) Tj ET");
                var content = Encoding.ASCII.GetBytes(string.Join('\n', lines));
                objects.Add(Stream($"/Length {content.Length}", content));
            }
        }

        using var output = new MemoryStream();
        Append(output, "%PDF-1.7\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            Append(output, $"{i + 1} 0 obj\n");
            output.Write(objects[i]);
            Append(output, "\nendobj\n");
        }

        var xref = output.Position;
        Append(output, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            Append(output, $"{offset:D10} 00000 n \n");
        }

        Append(output, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();

        static byte[] Stream(string dictionary, byte[] data) =>
            [.. Encoding.ASCII.GetBytes($"<< {dictionary} >>\nstream\n"), .. data, .. Encoding.ASCII.GetBytes("\nendstream")];

        static void Append(MemoryStream stream, string text) => stream.Write(Encoding.ASCII.GetBytes(text));
    }

    /// <summary>About <paramref name="sentences"/> sentences of filler prose, distinct per <paramref name="seed"/>.</summary>
    public static string Prose(int seed, int sentences)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < sentences; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            builder.Append("Statement ").Append(seed).Append('-').Append(i)
                .Append(" says that the structure runs beside the vessel and is supplied by its branches.");
        }

        return builder.ToString();
    }

    private static IEnumerable<string> Wrap(string text)
    {
        var line = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > CharsPerLine)
            {
                yield return line.ToString();
                line.Clear();
            }

            if (line.Length > 0)
            {
                line.Append(' ');
            }

            line.Append(word);
        }

        if (line.Length > 0)
        {
            yield return line.ToString();
        }
    }
}
