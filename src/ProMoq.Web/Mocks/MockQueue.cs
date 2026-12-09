using System.Threading.Channels;

namespace ProMoq.Web.Mocks;

/// <summary>A mock waiting to be generated. Its requested count is read from the database when the job starts.</summary>
public sealed record MockJob(Guid MockId);

/// <summary>
/// The in-memory generation queue, read by one <see cref="MockGenerationService"/>, so mocks are generated one at a
/// time (questions within a mock run in parallel). Lost on restart: startup recovery settles those mocks.
/// </summary>
public sealed class MockQueue
{
    private readonly Channel<MockJob> _channel =
        Channel.CreateUnbounded<MockJob>(new UnboundedChannelOptions { SingleReader = true });

    public ChannelReader<MockJob> Reader => _channel.Reader;

    public void Enqueue(MockJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!_channel.Writer.TryWrite(job))
        {
            throw new InvalidOperationException("The mock generation queue is closed.");
        }
    }
}
