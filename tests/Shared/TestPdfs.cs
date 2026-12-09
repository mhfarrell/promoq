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
