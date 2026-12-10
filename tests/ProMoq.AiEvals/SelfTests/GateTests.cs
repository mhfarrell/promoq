using FluentAssertions;

namespace ProMoq.AiEvals.SelfTests;

/// <summary>The opt-in gate: only the flag plus both keys opens it; keys alone never do.</summary>
public class GateTests
{
    private static readonly AiEvalKeys BothKeys = new("llm-placeholder", "voyage-placeholder");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("true")]
    [InlineData("yes")]
    [InlineData("11")]
    public void Gate_KeysOnly_Skips(string? flag)
    {
        var gate = AiEvalGate.Evaluate(flag, BothKeys);

        gate.IsOpen.Should().BeFalse();
        gate.SkipReason.Should().Contain(AiEvalGate.FlagVariable + "=1");
    }

    [Theory]
    [InlineData("1")]
    [InlineData(" 1 ")]
    public void Gate_FlagAndKeys_Opens(string flag)
    {
        var gate = AiEvalGate.Evaluate(flag, BothKeys);

        gate.IsOpen.Should().BeTrue();
        gate.SkipReason.Should().BeNull();
    }

    [Theory]
    [InlineData(null, "voyage-placeholder", AiEvalGate.LlmKeyVariable)]
    [InlineData("llm-placeholder", " ", AiEvalGate.VoyageKeyVariable)]
    public void Gate_FlagMissingKey_Skips(string? llmKey, string? voyageKey, string missing)
    {
        var gate = AiEvalGate.Evaluate("1", new AiEvalKeys(llmKey, voyageKey));

        gate.IsOpen.Should().BeFalse();
        gate.SkipReason.Should().Contain(missing);
    }

    [Fact]
    public void Gate_NoKeysNoFlag_Skips() =>
        AiEvalGate.Evaluate(null, new AiEvalKeys(null, null)).IsOpen.Should().BeFalse();

    [Fact]
    public void Gate_Reason_HidesKeys()
    {
        var closed = AiEvalGate.Evaluate("1", new AiEvalKeys("llm-placeholder", null));

        closed.SkipReason.Should().NotContain("llm-placeholder").And.Contain(AiEvalGate.VoyageKeyVariable);
        closed.Keys.ToString().Should().NotContain("llm-placeholder").And.Contain("redacted");
    }

    [Fact]
    public void Attribute_Follows_Gate()
    {
        var attribute = new AiEvalFactAttribute();

        // This process normally has no flag, so the attribute must carry the skip reason; with the gate open, none.
        attribute.Skip.Should().Be(AiEvalGate.Current.IsOpen ? null : AiEvalGate.Current.SkipReason);
    }

    [Fact]
    public async Task Fixture_Closed_NeverRuns()
    {
        var fixture = new AiEvalFixture(AiEvalGate.Evaluate(null, BothKeys));

        await fixture.InitializeAsync();
        var run = () => fixture.GetRunAsync();

        await run.Should().ThrowAsync<InvalidOperationException>().WithMessage("*gate is closed*");
        fixture.RunStarted.Should().BeFalse();
        await fixture.DisposeAsync();
    }

    [Fact]
    public void Gate_Has_UserSecretsId() =>
        typeof(AiEvalGate).Assembly
            .GetCustomAttributes(typeof(Microsoft.Extensions.Configuration.UserSecrets.UserSecretsIdAttribute), false)
            .Should().ContainSingle("the README tells Matt to store the keys with dotnet user-secrets");

    [Fact]
    public void RepoRoot_FindsSolution() =>
        File.Exists(Path.Combine(RepoRoot.Find(), "ProMoq.slnx")).Should().BeTrue();
}
