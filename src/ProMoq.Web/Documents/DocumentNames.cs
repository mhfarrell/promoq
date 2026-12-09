using System.Text;
using ProMoq.Web.Data;

namespace ProMoq.Web.Documents;

/// <summary>
/// Turns an uploaded file name into a display name (S2.1.2). The name is untrusted and is only ever shown as text and
/// stored through EF Core parameters; it is never used as a path. Path parts, control characters, bidi controls and
/// unpaired surrogates are removed; everything else, including quotes, semicolons and angle brackets, is kept as is.
/// </summary>
public static class DocumentNames
{
    public const string Fallback = "Untitled.pdf";

    public static string ToDisplayName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return Fallback;
        }

        // Both separators on every OS: Path.GetFileName ignores '\' on Linux.
        var name = fileName[(fileName.LastIndexOfAny(['/', '\\']) + 1)..];

        var builder = new StringBuilder(name.Length);
        var pendingSpace = false;
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]))
                {
                    AppendPendingSpace(builder, ref pendingSpace);
                    builder.Append(c).Append(name[i + 1]);
                    i++;
                }

                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0; // Tabs and line breaks too: "Week 1\tnotes" keeps its gap.
                continue;
            }

            if (char.IsLowSurrogate(c) || char.IsControl(c) || IsBidiControl(c))
            {
                continue;
            }

            AppendPendingSpace(builder, ref pendingSpace);
            builder.Append(c);
        }

        if (builder.Length > Document.NameMaxLength)
        {
            var cut = Document.NameMaxLength;
            if (char.IsHighSurrogate(builder[cut - 1]))
            {
                cut--; // Never split a surrogate pair.
            }

            builder.Length = cut;
        }

        var displayName = builder.ToString().TrimEnd();
        return displayName.Length == 0 ? Fallback : displayName;
    }

    private static void AppendPendingSpace(StringBuilder builder, ref bool pendingSpace)
    {
        if (pendingSpace)
        {
            builder.Append(' ');
            pendingSpace = false;
        }
    }

    /// <summary>Marks and overrides that can make a name display differently from its characters.</summary>
    private static bool IsBidiControl(char c) =>
        c is (char)0x061C or (char)0x200E or (char)0x200F
        || c is >= (char)0x202A and <= (char)0x202E
        || c is >= (char)0x2066 and <= (char)0x2069;
}
