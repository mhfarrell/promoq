using System.Text;

namespace ProMoq.Web.Exams;

/// <summary>Short excerpts of passage text for the review page (S5.1.2 AC1).</summary>
public static class ReviewExcerpt
{
    /// <summary>
    /// Collapses every run of whitespace to one space and trims, then keeps at most
    /// <see cref="ReviewText.ExcerptMaxLength"/> characters, cutting at a word boundary when one falls in the back half
    /// of the limit. <see cref="ReviewText.Ellipsis"/> is appended only when the text was cut.
    /// </summary>
    public static string Create(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var collapsed = Collapse(text);
        const int max = ReviewText.ExcerptMaxLength;
        if (collapsed.Length <= max)
        {
            return collapsed;
        }

        int cut;
        if (collapsed[max] == ' ')
        {
            cut = max; // The next word starts right after the limit: the cut is already on a boundary.
        }
        else
        {
            var lastSpace = collapsed.LastIndexOf(' ', max - 1);
            cut = lastSpace >= max / 2 ? lastSpace : max;
        }

        if (cut == max && char.IsHighSurrogate(collapsed[cut - 1]))
        {
            cut--; // Never split a surrogate pair on a hard cut.
        }

        return collapsed[..cut].TrimEnd() + ReviewText.Ellipsis;
    }

    private static string Collapse(string text)
    {
        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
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
}
