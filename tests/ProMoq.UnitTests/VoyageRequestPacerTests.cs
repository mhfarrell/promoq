using FluentAssertions;
using Microsoft.Extensions.Options;
using ProMoq.Tests.Shared;
using ProMoq.Web.Ai;

namespace ProMoq.UnitTests;

/// <summary>
/// S2.2.4 AC1: after a 429 the pacer slows down, then doubles back for each quiet minute; limits Voyage states hold until
/// restart, and nothing ever goes above the configuration.
/// </summary>
[Trait("Story", "S2.2.4 AC1")]
public class VoyageRequestPacerTests
{
    private readonly InstantTimeProvider _time = new();

    [Fact]
    public async Task Stated_limits_set_the_pace()
    {
        var pacer = Create();

        pacer.SlowDown(statedRequestsPerMinute: 3, statedTokensPerMinute: 10_000).Should().Be((3, 10_000));
        for (var i = 0; i < 4; i++)
        {
            await pacer.WaitAsync(100, CancellationToken.None);
        }

        _time.Delays.Should().Equal(new[] { TimeSpan.FromMinutes(1) }, "the fourth request waits for the first to leave the minute");
    }

    [Fact]
    public async Task Unstated_limits_halve_sent()
    {
        var pacer = Create();
        for (var i = 0; i < 40; i++)
        {
            await pacer.WaitAsync(1_000, CancellationToken.None);
        }

        pacer.SlowDown(null, null).Should().Be((20, 20_000));
        pacer.SlowDown(null, null).Should().Be((10, 10_000), "each further 429 halves again, down to the floor");
    }

    [Fact]
    public async Task Unstated_limits_floor_at_lowest()
    {
        var pacer = Create();
        await pacer.WaitAsync(50, CancellationToken.None);

        pacer.SlowDown(null, null).Should().Be(
            (VoyageRequestPacer.LowestRequestsPerMinute, VoyageRequestPacer.LowestTokensPerMinute));
    }

    [Fact]
    public void Limits_are_never_raised()
    {
        var pacer = Create(requestsPerMinute: 2, tokensPerMinute: 5_000);

        pacer.SlowDown(3, 10_000).Should().Be((2, 5_000));
        pacer.SlowDown(null, null).Should().Be((2, 5_000));
        pacer.SlowDown(1, null).Should().Be((1, 5_000), "a stated figure applies on its own");
    }

    [Fact]
    public async Task Lowered_limits_apply_at_once()
    {
        var pacer = Create(requestsPerMinute: 10);
        for (var i = 0; i < 3; i++)
        {
            await pacer.WaitAsync(10, CancellationToken.None);
        }

        pacer.SlowDown(3, null);
        await pacer.WaitAsync(10, CancellationToken.None);

        _time.Delays.Should().Equal(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Quiet_minutes_restore_limits()
    {
        var pacer = Create();
        await pacer.WaitAsync(1_000, CancellationToken.None);
        pacer.SlowDown(null, null).Should().Be((3, 10_000));

        await Task.Delay(TimeSpan.FromSeconds(59), _time);
        (pacer.RequestsPerMinute, pacer.TokensPerMinute).Should().Be((3, 10_000), "a full minute hasn't passed");

        await Task.Delay(TimeSpan.FromSeconds(1), _time);
        (pacer.RequestsPerMinute, pacer.TokensPerMinute).Should().Be((6, 20_000), "one quiet minute doubles both");

        await Task.Delay(TimeSpan.FromMinutes(10), _time);
        (pacer.RequestsPerMinute, pacer.TokensPerMinute).Should().Be((2_000, 8_000_000), "capped at the configuration");
    }

    [Fact]
    public async Task New_429_restarts_recovery()
    {
        var pacer = Create();
        pacer.SlowDown(null, null);
        await Task.Delay(TimeSpan.FromSeconds(50), _time);
        pacer.SlowDown(null, null);

        await Task.Delay(TimeSpan.FromSeconds(50), _time);
        pacer.RequestsPerMinute.Should().Be(3, "the last 429 was under a minute ago");

        await Task.Delay(TimeSpan.FromSeconds(10), _time);
        pacer.RequestsPerMinute.Should().Be(6);
    }

    [Fact]
    public async Task Stated_limits_are_sticky()
    {
        var pacer = Create();
        pacer.SlowDown(3, 10_000);

        await Task.Delay(TimeSpan.FromMinutes(30), _time);

        (pacer.RequestsPerMinute, pacer.TokensPerMinute).Should().Be((3, 10_000), "Voyage's stated limits hold until restart");
    }

    private VoyageRequestPacer Create(int requestsPerMinute = 2_000, int tokensPerMinute = 8_000_000) =>
        new(Options.Create(new EmbeddingOptions { RequestsPerMinute = requestsPerMinute, TokensPerMinute = tokensPerMinute }), _time);
}
