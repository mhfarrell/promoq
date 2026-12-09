using System.Globalization;
using System.Text;

namespace ProMoq.Web.Documents;

/// <summary>
/// Makes extracted PDF text safe to store and consistent to chunk. Removes NUL and other control characters
/// (PostgreSQL text can't hold NUL), unpaired surrogates (not valid UTF-8) and invisible format characters such as
/// soft hyphens and bidi overrides; turns every other kind of whitespace into a plain space; collapses runs of spaces.
/// Lines are joined into paragraphs, and paragraphs (separated by blank lines) are joined with <c>"\n\n"</c>.
/// Culture-independent, so the same input gives the same output on every machine.
/// </summary>
public static class TextCleaner
{
    public const string ParagraphSeparator = "\n\n";

    // Named instead of escaped so no invisible character can slip into the source.
    private const char NextLine = (char)0x0085;
    private const char LineSeparator = (char)0x2028;
    private const char ParagraphSeparatorChar = (char)0x2029;
    private const char ZeroWidthNonJoiner = (char)0x200C;
    private const char ZeroWidthJoiner = (char)0x200D;

    public static string Clean(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var filtered = Filter(raw);

        var paragraphs = new List<string>();
        var paragraph = new StringBuilder();
        foreach (var line in filtered.Split('\n'))
        {
            var collapsed = CollapseSpaces(line);
            if (collapsed.Length == 0)
            {
                Flush(paragraphs, paragraph);
                continue;
            }

            if (paragraph.Length > 0)
            {
                paragraph.Append(' ');
            }

            paragraph.Append(collapsed);
        }

        Flush(paragraphs, paragraph);
        return string.Join(ParagraphSeparator, paragraphs);
    }

    /// <summary>One pass over the characters: line breaks become <c>'\n'</c>, other whitespace a space, junk is dropped.</summary>
    private static string Filter(string raw)
    {
        var builder = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];

            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < raw.Length && char.IsLowSurrogate(raw[i + 1]))
                {
                    builder.Append(c).Append(raw[i + 1]);
                    i++;
                }

                continue; // An unpaired high surrogate is dropped.
            }

            if (char.IsLowSurrogate(c))
            {
                continue; // Unpaired.
            }

            switch (c)
            {
                case '\r':
                    builder.Append('\n');
                    if (i + 1 < raw.Length && raw[i + 1] == '\n')
                    {
                        i++;
                    }

                    continue;
                case '\n' or '\v' or '\f' or NextLine or LineSeparator:
                    builder.Append('\n');
                    continue;
                case ParagraphSeparatorChar:
                    builder.Append('\n').Append('\n');
                    continue;
            }

            if (char.IsWhiteSpace(c))
            {
                builder.Append(' ');
            }
            else if (!char.IsControl(c) && !IsInvisibleFormat(c))
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>Soft hyphens, zero-width spaces, byte-order marks, bidi controls and the like.</summary>
    private static bool IsInvisibleFormat(char c) =>
        char.GetUnicodeCategory(c) == UnicodeCategory.Format
        && c is not ZeroWidthNonJoiner and not ZeroWidthJoiner; // They change how some scripts render: keep them.

    private static string CollapseSpaces(string line)
    {
        var builder = new StringBuilder(line.Length);
        var pendingSpace = false;
        foreach (var c in line)
        {
            if (c == ' ')
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    private static void Flush(List<string> paragraphs, StringBuilder paragraph)
    {
        if (paragraph.Length > 0)
        {
            paragraphs.Add(paragraph.ToString());
            paragraph.Clear();
        }
    }
}
