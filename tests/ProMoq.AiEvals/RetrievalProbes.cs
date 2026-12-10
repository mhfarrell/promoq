using System.Text;

namespace ProMoq.AiEvals;

/// <summary>Which demo document a probe's expected passage comes from.</summary>
public enum DemoDocument
{
    Grays,
    Wikipedia,
}

/// <summary>
/// A known question and the passage that answers it. Passage IDs can't be known before ingestion, so the expected
/// passage is "a passage of <see cref="Document"/> that contains every one of <see cref="Terms"/>" (word prefixes,
/// ignoring case and punctuation, see <see cref="ProbeMatcher"/>).
/// </summary>
public sealed record RetrievalProbe(string Question, DemoDocument Document, IReadOnlyList<string> Terms);

/// <summary>
/// The probes, written from the content of Gray's Anatomy (1918) and the Wikipedia "Brachial plexus" article. A free
/// self-test (<c>SelfTests.ProbeTests</c>) runs both committed PDFs through the app's extractor, cleaner and chunker and
/// checks that every probe matches at least one passage of its expected document, so no probe is dead before a paid
/// run. The self-test proves a match exists, not that it answers the question: the Wikipedia text never says "Erb's
/// palsy" (its one "Erb" is "Erb's point", in a passage on sports injuries), so the birth-injury probe uses the text's
/// own "shoulder dystocia" and "obstetric" wording, which only the birth-injury passage holds.
/// </summary>
public static class RetrievalProbes
{
    public static IReadOnlyList<RetrievalProbe> All { get; } =
    [
        new("Which spinal nerves form the brachial plexus?", DemoDocument.Wikipedia, ["cervical", "thoracic", "plexus"]),
        new("Which spinal nerves unite to form the brachial plexus?", DemoDocument.Grays, ["cervical", "thoracic", "plexus"]),
        new("Which nerve supplies the deltoid muscle?", DemoDocument.Grays, ["axillary", "delto"]),
        new("Which nerve supplies the serratus anterior muscle?", DemoDocument.Wikipedia, ["long thoracic", "serratus"]),
        new("Which birth injury can damage the brachial plexus?", DemoDocument.Wikipedia, ["shoulder dystocia", "obstetric"]),
    ];
}

/// <summary>Matches probe terms against passage text, ignoring case, punctuation and line breaks.</summary>
public static class ProbeMatcher
{
    /// <summary>True when every term starts a word (or run of words) in <paramref name="passageText"/>.</summary>
    public static bool Matches(string passageText, IReadOnlyList<string> terms)
    {
        ArgumentNullException.ThrowIfNull(terms);
        var text = " " + Normalise(passageText) + " ";
        return terms.Count > 0 && terms.All(term => text.Contains(" " + Normalise(term), StringComparison.Ordinal));
    }

    /// <summary>Lower case, letters and digits only, single spaces.</summary>
    public static string Normalise(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                result.Append(char.ToLowerInvariant(c));
                space = false;
            }
            else if (!space && result.Length > 0)
            {
                result.Append(' ');
                space = true;
            }
        }

        return result.ToString().TrimEnd();
    }
}
