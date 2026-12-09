using FluentAssertions;
using ProMoq.Web.Ai;
using ProMoq.Web.Mocks;

namespace ProMoq.UnitTests;

/// <summary>Sorting Claude API errors into causes, and the reason each cause gives a mock (S3.2.5).</summary>
[Trait("Story", "S3.2.5")]
public class ClaudeErrorsTests
{
    [Theory]
    [InlineData(400, null, "Your credit balance is too low", GenerationFailureCause.NoCredit)]
    [InlineData(402, null, null, GenerationFailureCause.NoCredit)]
    [InlineData(400, "billing_error", null, GenerationFailureCause.NoCredit)]
    [InlineData(401, null, null, GenerationFailureCause.BadKey)]
    [InlineData(403, "", null, GenerationFailureCause.BadKey)]
    [InlineData(429, null, null, GenerationFailureCause.RateLimited)]
    [InlineData(503, null, null, GenerationFailureCause.Overloaded)]
    [InlineData(529, null, null, GenerationFailureCause.Overloaded)]
    [InlineData(500, "api_error", "credit balance", GenerationFailureCause.Other)]
    [InlineData(429, "api_error", null, GenerationFailureCause.Other)]
    [InlineData(null, "overloaded_error", null, GenerationFailureCause.Overloaded)]
    [InlineData(null, null, null, GenerationFailureCause.Other)]
    public void S3_2_5_AC2_Classify(int? status, string? type, string? message, GenerationFailureCause cause) =>
        ClaudeErrors.Classify(status, type, message).Should().Be(cause);

    [Theory]
    [InlineData(GenerationFailureCause.NoCredit, MockMessages.NoCredit)]
    [InlineData(GenerationFailureCause.BadKey, MockMessages.BadKey)]
    [InlineData(GenerationFailureCause.RateLimited, MockMessages.RateLimited)]
    [InlineData(GenerationFailureCause.Overloaded, MockMessages.Overloaded)]
    [InlineData(GenerationFailureCause.Other, MockMessages.NoneGenerated)]
    [InlineData(null, MockMessages.NoneGenerated)]
    public void S3_2_5_AC2_Cause_message(GenerationFailureCause? cause, string reason) =>
        MockMessages.NoneGeneratedFor(cause).Should().Be(reason);

    [Fact]
    public void S3_2_5_AC3_Log_text_one_line()
    {
        var logged = ClaudeErrors.ForLog("line one\nline two " + new string('x', 500));

        logged.Should().StartWith("line one line two").And.EndWith("...").And.NotContain("\n");
        logged.Length.Should().Be(ClaudeErrors.MaxLoggedMessageLength + 3);
        ClaudeErrors.ForLog(null).Should().Be("none");
    }
}
