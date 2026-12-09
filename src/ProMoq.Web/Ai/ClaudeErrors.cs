namespace ProMoq.Web.Ai;

/// <summary>
/// Why a question-service call failed, as far as the app can tell the student something useful (S3.2.5). Carried on
/// <see cref="QuestionGenerationException.Cause"/>; anything not listed here is <see cref="Other"/>.
/// </summary>
public enum GenerationFailureCause
{
    /// <summary>Any other failure: a bad request, a server error, a timeout, unusable output.</summary>
    Other = 0,

    /// <summary>The account's credit balance is too low.</summary>
    NoCredit,

    /// <summary>The key was refused: an authentication or permission error.</summary>
    BadKey,

    /// <summary>The account is being rate-limited.</summary>
    RateLimited,

    /// <summary>The service is overloaded or unavailable.</summary>
    Overloaded,
}

/// <summary>Sorts a Claude API error into a <see cref="GenerationFailureCause"/> (S3.2.5).</summary>
public static class ClaudeErrors
{
    /// <summary>The longest stretch of Anthropic's error message that gets logged.</summary>
    public const int MaxLoggedMessageLength = 300;

    /// <summary>
    /// The cause of an API error from its HTTP status, Anthropic's <c>error.type</c> and <c>error.message</c>. The
    /// type wins over the status. A low credit balance has no type or code of its own (it arrives as a 400
    /// <c>invalid_request_error</c>), so it's recognised by its message, the one place the message is matched.
    /// </summary>
    public static GenerationFailureCause Classify(int? status, string? errorType, string? apiMessage)
    {
        var badRequest = errorType == "invalid_request_error" || (string.IsNullOrEmpty(errorType) && status == 400);
        if (errorType == "billing_error" || status == 402 || (badRequest && MentionsCredit(apiMessage)))
        {
            return GenerationFailureCause.NoCredit;
        }

        return errorType switch
        {
            "authentication_error" or "permission_error" => GenerationFailureCause.BadKey,
            "rate_limit_error" => GenerationFailureCause.RateLimited,
            "overloaded_error" => GenerationFailureCause.Overloaded,
            null or "" => status switch
            {
                401 or 403 => GenerationFailureCause.BadKey,
                429 => GenerationFailureCause.RateLimited,
                503 or 529 => GenerationFailureCause.Overloaded,
                _ => GenerationFailureCause.Other,
            },
            _ => GenerationFailureCause.Other,
        };
    }

    /// <summary>Anthropic's message on one line, cut to <see cref="MaxLoggedMessageLength"/>; "none" when absent.</summary>
    public static string ForLog(string? apiMessage)
    {
        if (string.IsNullOrWhiteSpace(apiMessage))
        {
            return "none";
        }

        var oneLine = apiMessage.ReplaceLineEndings(" ").Trim();
        return oneLine.Length <= MaxLoggedMessageLength ? oneLine : string.Concat(oneLine.AsSpan(0, MaxLoggedMessageLength), "...");
    }

    private static bool MentionsCredit(string? apiMessage) =>
        apiMessage is not null && apiMessage.Contains("credit balance", StringComparison.OrdinalIgnoreCase);
}
