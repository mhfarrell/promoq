using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ProMoq.Web.Mocks;
using ProMoq.Web.Retrieval;

namespace ProMoq.UnitTests;

/// <summary>Starting a mock: the count checks, and what a start creates and queues.</summary>
public class MockGeneratorTests
{
    private readonly Mock<IPassageRetriever> _retriever = new();
    private readonly Mock<IMockStore> _store = new(MockBehavior.Strict);
    private readonly MockQueue _queue = new();

    [Fact]
    public async Task S3_1_2_AC2_More_than_possible_is_refused_with_the_count()
    {
        Possible(7);

        var result = await Generator().StartAsync(10, CancellationToken.None);

        result.Started.Should().BeFalse();
        result.MockId.Should().BeNull();
        result.Possible.Should().Be(7);
        result.Error.Should().Be("Choose between 5 and 7 questions: only 7 are possible from your Ready documents.");
        _queue.Reader.TryRead(out _).Should().BeFalse("nothing is queued");
    }

    [Theory]
    [InlineData(4)]
    [InlineData(21)]
    public async Task S4_1_1_AC1_A_count_outside_5_to_20_is_refused(int count)
    {
        Possible(50);

        var result = await Generator().StartAsync(count, CancellationToken.None);

        result.Started.Should().BeFalse();
        result.Possible.Should().Be(50);
        result.Error.Should().Be("Choose between 5 and 20 questions.");
    }

    [Theory]
    [InlineData(0, MockMessages.NothingPossible)]
    [InlineData(1, "Only 1 question is possible from your Ready documents, and a mock needs at least 5. Add more material.")]
    [InlineData(3, "Only 3 questions are possible from your Ready documents, and a mock needs at least 5. Add more material.")]
    public async Task S3_1_2_AC2_Too_little_material_is_refused(int possible, string error)
    {
        Possible(possible);

        var result = await Generator().StartAsync(5, CancellationToken.None);

        result.Started.Should().BeFalse();
        result.Possible.Should().Be(possible);
        result.Error.Should().Be(error);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(12)]
    public async Task S3_2_4_AC1_A_valid_count_creates_and_queues_the_mock(int count)
    {
        Possible(12);
        var id = Guid.NewGuid();
        _store.Setup(s => s.CreateAsync(count, It.IsAny<CancellationToken>())).ReturnsAsync(id);

        var result = await Generator().StartAsync(count, CancellationToken.None);

        result.Should().Be(new MockStartResult(id, 12, null));
        _queue.Reader.TryRead(out var job).Should().BeTrue();
        job.Should().Be(new MockJob(id));
    }

    [Fact]
    public async Task S3_1_2_AC2_Possible_count_is_the_usable_passages()
    {
        Possible(37);

        (await Generator().CountPossibleAsync(CancellationToken.None)).Should().Be(37);
    }

    [Fact]
    public void S3_2_4_AC1_MaxParallel_defaults_to_3()
    {
        Options().Value.MaxParallel.Should().Be(3);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("11")]
    public void S3_2_4_AC1_MaxParallel_out_of_range_is_refused(string value)
    {
        var options = Options(("Generation:MaxParallel", value));

        var act = () => options.Value;

        act.Should().Throw<OptionsValidationException>().WithMessage("*Generation:MaxParallel*");
    }

    private void Possible(int count) =>
        _retriever.Setup(r => r.CountUsableAsync(It.IsAny<CancellationToken>())).ReturnsAsync(count);

    private MockGenerator Generator() =>
        new(_retriever.Object, _store.Object, _queue, NullLogger<MockGenerator>.Instance);

    private static IOptions<GenerationOptions> Options(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value)))
            .Build();
        var services = new ServiceCollection().AddMockGeneration(configuration);
        return services.BuildServiceProvider().GetRequiredService<IOptions<GenerationOptions>>();
    }
}
