using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProMoq.Web.Ai;

/// <summary>
/// The JSON schemas Claude answers in (structured outputs, <c>output_config.format</c>) and their parsers. Model
/// output is untrusted: it's parsed into data and never run or rendered (S3.2.2 AC3). Output that can't be mapped onto
/// the contract (not JSON, a missing field, a wrong type, a correct option that is no letter A to D) throws
/// <see cref="QuestionGenerationException"/>; a question that maps but breaks the rules (fewer or repeated options, an
/// index out of range, a cited ID that wasn't in the input) is returned as-is, for the pipeline's code checks to reject
/// (S3.2.3 AC1).
/// No exception message carries the output itself.
/// </summary>
public static class ClaudeOutput
{
    public const string Yes = "yes";

    public const string No = "no";

    /// <summary>The problem code for "no problem found"; the only one a pass may carry.</summary>
    public const string NoProblem = "none";

    /// <summary>The check's problem codes, and the fixed log text each maps to (no model text reaches the log).</summary>
    public static IReadOnlyDictionary<string, string> CheckProblems { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [NoProblem] = "The check answered no without naming a problem.",
        ["marked_answer_wrong"] = "The cited passages don't support the marked answer.",
        ["another_option_correct"] = "Another option is also correct according to the cited passages.",
        ["not_answerable"] = "The cited passages don't contain enough to decide.",
    };

    /// <summary>
    /// The question's shape. Options are an object with exactly the keys A to D, so the schema itself guarantees four
    /// options and a correct option among them. Cited IDs aren't limited to the input in the schema: a per-request enum
    /// would recompile the grammar on every call, and the pipeline checks the IDs anyway (S3.2.1 AC3).
    /// </summary>
    public static IReadOnlyDictionary<string, JsonElement> QuestionSchema { get; } = Schema(new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["stem"] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = $"The question, at most {ClaudePrompts.MaxStemLength} characters.",
            },
            ["options"] = new JsonObject
            {
                ["type"] = "object",
                ["description"] = $"Four different options, each at most {ClaudePrompts.MaxOptionLength} characters.",
                ["properties"] = new JsonObject
                {
                    ["A"] = Option(),
                    ["B"] = Option(),
                    ["C"] = Option(),
                    ["D"] = Option(),
                },
                ["required"] = new JsonArray("A", "B", "C", "D"),
                ["additionalProperties"] = false,
            },
            ["correct_option"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("A", "B", "C", "D") },
            ["explanation"] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = $"Why the correct option is right, at most {ClaudePrompts.MaxExplanationLength} characters.",
            },
            ["cited_passage_ids"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject { ["type"] = "integer" },
                ["description"] = "The id of every passage that supports the correct answer.",
            },
        },
        ["required"] = new JsonArray("stem", "options", "correct_option", "explanation", "cited_passage_ids"),
        ["additionalProperties"] = false,
    });

    /// <summary>The check's shape: a yes or no, and a problem code.</summary>
    public static IReadOnlyDictionary<string, JsonElement> CheckSchema { get; } = Schema(new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["answer"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(Yes, No) },
            ["problem"] = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray(CheckProblems.Keys.Select(k => (JsonNode?)k).ToArray()),
            },
        },
        ["required"] = new JsonArray("answer", "problem"),
        ["additionalProperties"] = false,
    });

    /// <summary>Maps Claude's question JSON onto <see cref="GeneratedQuestion"/>.</summary>
    /// <exception cref="QuestionGenerationException">The text isn't JSON in the question's shape.</exception>
    public static GeneratedQuestion ParseQuestion(string text)
    {
        using var document = Parse(text);
        var root = RequireObject(document.RootElement, "the reply");

        var stem = RequireString(root, "stem");
        var options = ReadOptions(Require(root, "options"));
        var correctIndex = ReadCorrectIndex(Require(root, "correct_option"));
        var explanation = RequireString(root, "explanation");

        var citedElement = Require(root, "cited_passage_ids");
        if (citedElement.ValueKind != JsonValueKind.Array)
        {
            throw Invalid("cited_passage_ids is not an array");
        }

        var cited = new List<long>(citedElement.GetArrayLength());
        foreach (var id in citedElement.EnumerateArray())
        {
            if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var value))
            {
                throw Invalid("cited_passage_ids holds something other than whole numbers");
            }

            cited.Add(value);
        }

        return new GeneratedQuestion(stem, options, correctIndex, explanation, cited);
    }

    /// <summary>Maps Claude's check JSON onto <see cref="QuestionCheck"/>. A fail's reason is fixed text, never model output.</summary>
    /// <exception cref="QuestionGenerationException">The text isn't JSON in the check's shape.</exception>
    public static QuestionCheck ParseCheck(string text)
    {
        using var document = Parse(text);
        var root = RequireObject(document.RootElement, "the reply");

        var answer = RequireString(root, "answer").Trim();
        var problem = RequireString(root, "problem").Trim();
        if (!CheckProblems.TryGetValue(problem, out var reason))
        {
            throw Invalid("problem is not a known code");
        }

        return answer switch
        {
            // A yes that still names a problem contradicts itself, so it's treated as a no.
            Yes when problem != NoProblem => QuestionCheck.Fail(reason),
            Yes => QuestionCheck.Pass,
            No => QuestionCheck.Fail(reason),
            _ => throw Invalid("answer is neither yes nor no"),
        };
    }

    /// <summary>
    /// The schema's object form gives the A to D values present, in letter order (other keys ignored), so each index
    /// still matches its letter whenever all four are there. An array of strings, off schema, is taken as given.
    /// Fewer than four options is returned as-is for the code checks to reject.
    /// </summary>
    private static string[] ReadOptions(JsonElement options)
    {
        switch (options.ValueKind)
        {
            case JsonValueKind.Object:
                var present = new List<string>(ClaudePrompts.OptionLetters.Count);
                foreach (var letter in ClaudePrompts.OptionLetters)
                {
                    if (options.TryGetProperty(letter, out var value))
                    {
                        present.Add(value.ValueKind == JsonValueKind.String
                            ? value.GetString()!
                            : throw Invalid($"option {letter} is not a string"));
                    }
                }

                return [.. present];
            case JsonValueKind.Array:
                return options.EnumerateArray()
                    .Select(o => o.ValueKind == JsonValueKind.String ? o.GetString()! : throw Invalid("an option is not a string"))
                    .ToArray();
            default:
                throw Invalid("options is neither an object nor an array");
        }
    }

    /// <summary>A letter A to D gives its position; a whole number, off schema, is taken as given.</summary>
    private static int ReadCorrectIndex(JsonElement correct)
    {
        if (correct.ValueKind == JsonValueKind.Number && correct.TryGetInt32(out var index))
        {
            return index;
        }

        if (correct.ValueKind == JsonValueKind.String)
        {
            var position = IndexOf(ClaudePrompts.OptionLetters, correct.GetString()!.Trim());
            if (position >= 0)
            {
                return position;
            }
        }

        throw Invalid("correct_option is not one of A to D");
    }

    private static JsonDocument Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw Invalid("the reply has no text");
        }

        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            // The JsonException isn't kept: its message can quote the text.
            throw Invalid("the reply is not valid JSON");
        }
    }

    private static JsonElement Require(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) ? value : throw Invalid($"{name} is missing");

    private static JsonElement RequireObject(JsonElement element, string what) =>
        element.ValueKind == JsonValueKind.Object ? element : throw Invalid($"{what} is not an object");

    private static string RequireString(JsonElement parent, string name)
    {
        var value = Require(parent, name);
        return value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Invalid($"{name} is not a string");
    }

    private static int IndexOf(IReadOnlyList<string> values, string value)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (string.Equals(values[i], value, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static QuestionGenerationException Invalid(string problem) =>
        new($"Claude's output can't be used: {problem}.");

    // Lengths go in the description: structured outputs reject or drop maxLength, so the API can't enforce them.
    private static JsonObject Option() => new()
    {
        ["type"] = "string",
        ["description"] = $"At most {ClaudePrompts.MaxOptionLength} characters.",
    };

    private static Dictionary<string, JsonElement> Schema(JsonObject schema) =>
        schema.ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value));
}
