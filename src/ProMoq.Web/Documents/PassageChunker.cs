using System.Text;

namespace ProMoq.Web.Documents;

/// <summary>
/// Splits one page of cleaned text (<see cref="TextCleaner"/>) into passages of at most <c>maxChars</c> characters.
/// Whole paragraphs are packed together first; a paragraph that is too long is split between sentences, a sentence
/// that is too long between words, and a word that is too long is cut. Pure and culture-independent, so the same
/// page always gives the same passages.
/// </summary>
public static class PassageChunker
{
    /// <summary>The "about 1,000 characters" of S2.2.1, as a hard cap.</summary>
    public const int DefaultMaxChars = 1000;

    private const int MinMaxChars = 16;

    // Closing marks that may follow a sentence's final punctuation, e.g. `."` or `.)`.
    private static readonly string ClosingMarks = "\"')]}" + (char)0x2019 + (char)0x201D; // Plus curly closing quotes.

    private const char Ellipsis = (char)0x2026;

    public static IReadOnlyList<string> Split(string cleanedText, int maxChars = DefaultMaxChars)
    {
        ArgumentNullException.ThrowIfNull(cleanedText);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChars, MinMaxChars);

        var packer = new Packer(maxChars);
        foreach (var paragraph in Paragraphs(cleanedText))
        {
            if (paragraph.Length <= maxChars)
            {
                packer.Add(paragraph, TextCleaner.ParagraphSeparator);
                continue;
            }

            // A long paragraph starts its own passage, so the break before it falls on the paragraph boundary.
            packer.Flush();
            foreach (var sentence in Sentences(paragraph))
            {
                if (sentence.Length <= maxChars)
                {
                    packer.Add(sentence, " ");
                    continue;
                }

                foreach (var piece in WordPieces(sentence, maxChars))
                {
                    packer.Add(piece, " ");
                }
            }
        }

        packer.Flush();
        return packer.Passages;
    }

    /// <summary>
    /// Paragraphs, with a "paragraph" that doesn't end a sentence joined to the next one. PDF extraction often reports
    /// every wrapped line or heading as its own paragraph (OCR'd scans especially), and those aren't real breaks.
    /// </summary>
    private static List<string> Paragraphs(string text)
    {
        var paragraphs = new List<string>();
        var pending = new StringBuilder();
        foreach (var part in text.Split(TextCleaner.ParagraphSeparator))
        {
            var trimmed = part.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (pending.Length > 0)
            {
                pending.Append(' ');
            }

            pending.Append(trimmed);
            if (EndsSentence(trimmed))
            {
                paragraphs.Add(pending.ToString());
                pending.Clear();
            }
        }

        if (pending.Length > 0)
        {
            paragraphs.Add(pending.ToString());
        }

        return paragraphs;
    }

    private static bool EndsSentence(string text)
    {
        var i = text.Length - 1;
        while (i >= 0 && ClosingMarks.Contains(text[i], StringComparison.Ordinal))
        {
            i--;
        }

        return i >= 0 && IsSentenceEnd(text[i]);
    }

    private static bool IsSentenceEnd(char c) => c is '.' or '!' or '?' or ':' or Ellipsis;

    /// <summary>
    /// Splits after <c>. ! ?</c> or an ellipsis (plus any closing marks) followed by a space and a character that isn't lower case,
    /// so "e.g. the" stays together. Cleaned text has single spaces only.
    /// </summary>
    private static List<string> Sentences(string paragraph)
    {
        var sentences = new List<string>();
        var start = 0;
        for (var i = 0; i < paragraph.Length; i++)
        {
            if (paragraph[i] is not ('.' or '!' or '?' or Ellipsis))
            {
                continue;
            }

            var end = i + 1;
            while (end < paragraph.Length && ClosingMarks.Contains(paragraph[end], StringComparison.Ordinal))
            {
                end++;
            }

            if (end + 1 < paragraph.Length && paragraph[end] == ' ' && !char.IsLower(paragraph[end + 1]))
            {
                sentences.Add(paragraph[start..end]);
                start = end + 1;
                i = end;
            }
        }

        if (start < paragraph.Length)
        {
            sentences.Add(paragraph[start..]);
        }

        return sentences;
    }

    /// <summary>Packs the words of an over-long sentence; a single word longer than the cap is cut.</summary>
    private static IEnumerable<string> WordPieces(string sentence, int maxChars)
    {
        foreach (var word in sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var rest = word;
            while (rest.Length > maxChars)
            {
                var cut = maxChars;
                if (char.IsHighSurrogate(rest[cut - 1]))
                {
                    cut--; // Never split a surrogate pair.
                }

                yield return rest[..cut];
                rest = rest[cut..];
            }

            yield return rest;
        }
    }

    private sealed class Packer(int maxChars)
    {
        private readonly StringBuilder _current = new();

        public List<string> Passages { get; } = [];

        public void Add(string unit, string separator)
        {
            if (_current.Length > 0 && _current.Length + separator.Length + unit.Length > maxChars)
            {
                Flush();
            }

            if (_current.Length > 0)
            {
                _current.Append(separator);
            }

            _current.Append(unit);
        }

        public void Flush()
        {
            if (_current.Length > 0)
            {
                Passages.Add(_current.ToString());
                _current.Clear();
            }
        }
    }
}
