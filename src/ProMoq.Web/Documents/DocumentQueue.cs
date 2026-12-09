using System.Threading.Channels;

namespace ProMoq.Web.Documents;

/// <summary>An accepted upload waiting to be processed. <see cref="FilePath"/> is a temp file the job owns.</summary>
public sealed record DocumentJob(Guid DocumentId, string FilePath);

/// <summary>
/// The in-memory processing queue, read by one <see cref="DocumentProcessingService"/>, so documents are processed
/// one at a time (D10). Jobs are tiny; the PDFs wait on disk. Lost on restart: startup marks those documents Failed.
/// </summary>
public sealed class DocumentQueue
{
    private readonly Channel<DocumentJob> _channel =
        Channel.CreateUnbounded<DocumentJob>(new UnboundedChannelOptions { SingleReader = true });

    public ChannelReader<DocumentJob> Reader => _channel.Reader;

    public void Enqueue(DocumentJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!_channel.Writer.TryWrite(job))
        {
            throw new InvalidOperationException("The document processing queue is closed.");
        }
    }
}
